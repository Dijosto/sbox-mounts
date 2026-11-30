using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace RealVirtuality;

/// <summary>
/// Reading and decoding textures is most of the cost of showing a model for the first time.
/// It needs nothing from the engine, so it is done ahead of time on workers, and the main
/// thread is left with the upload.
/// </summary>
public abstract partial class RvGameMount
{
	/// <summary>
	/// Workers decoding at once. The rest of the machine stays free for the game.
	/// </summary>
	static readonly SemaphoreSlim Decoders = new( 6 );

	/// <summary>
	/// A decoded texture nothing uploaded in this long belongs to a model that was never drawn.
	/// </summary>
	const double UnclaimedSeconds = 60;

	/// <summary>
	/// Maximum unconsumed entries allowed in <see cref="decoding"/> so rapid movement cannot leak pixel buffers.
	/// </summary>
	const int MaxDecodedEntries = 256;

	sealed class Prefetched
	{
		public Task<ObjectSurface.Decoded> Work;

		/// <summary>
		/// When the decode finished, or zero while it waits or runs. Time spent queued doesn't count as unclaimed.
		/// </summary>
		public long Finished;
	}

	readonly ConcurrentDictionary<string, Prefetched> decoding = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, Task> warming = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Cancelled when the content is reset, so workers from a previous mount stop adding to this one.
	/// </summary>
	CancellationTokenSource lifetime = new();
	long lastEviction = Stopwatch.GetTimestamp();

	/// <summary>
	/// Decode the textures of a model in the background. The task completes once they are ready
	/// for <see cref="ImageFor"/> to upload, and never faults. Call from the main thread.
	/// </summary>
	internal Task WarmModel( string path ) => warming.GetOrAdd( path, WarmModelAsync );

	async Task WarmModelAsync( string path )
	{
		var token = lifetime.Token;
		EvictUnclaimed();

		try
		{
			var textures = await OnWorker( () => ModelTextures( path ), token );
			if ( token.IsCancellationRequested )
				return;

			await GameTask.WhenAll( textures.Select( texture => PrefetchTexture( texture, token ) ) );
		}
		catch ( Exception )
		{
			// The model is loaded the ordinary way, which reports what is wrong with it.
		}
	}

	/// <summary>
	/// Every archived texture the visual levels of a model and its fixed parts draw with.
	/// </summary>
	HashSet<string> ModelTextures( string path )
	{
		if ( Find( path ) is not { } asset )
			return [];
		var model = new OdolModel( asset.Read() );
		return ModelTextures( model, path, index => model.ReadVisualLod( index ), new AttachedModelParts( this ) );
	}

	internal async Task<T> PrepareBuilding<T>( Func<(T Geometry, HashSet<string> Textures)> prepare )
	{
		var token = lifetime.Token;
		EvictUnclaimed();
		var (geometry, textures) = await OnWorker( prepare, token );
		await GameTask.WhenAll( textures.Select( path => PrefetchTexture( path, token ) ) );
		token.ThrowIfCancellationRequested();
		return geometry;
	}

	internal HashSet<string> ModelTextures( OdolModel model, string path, Func<int, OdolModel.MeshData> read, AttachedModelParts parts )
	{
		var textures = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( int lod in model.VisualLods )
		{
			var mesh = read( lod );
			foreach ( var part in parts.Parts( mesh, model.Resolutions[lod], path ).Prepend( mesh ) )
			{
				foreach ( var section in part.Sections )
				{
					Add( section.Texture );
					foreach ( var layer in section.Multi?.Layers ?? [] )
						Add( layer.Path );
				}
			}
		}

		return textures;

		void Add( string texture )
		{
			if ( !string.IsNullOrEmpty( texture ) && !texture.StartsWith( '#' ) )
				textures.Add( texture );
		}
	}

	Task PrefetchTexture( string path, CancellationToken token )
	{
		if ( token.IsCancellationRequested || images.ContainsKey( path ) )
			return Task.CompletedTask;

		if ( decoding.TryGetValue( path, out var existing ) )
			return existing.Work;

		if ( decoding.Count >= MaxDecodedEntries )
		{
			EvictOverflow();
			if ( decoding.Count >= MaxDecodedEntries )
				return Task.CompletedTask;
		}

		return decoding.GetOrAdd( path, key => Prefetch( key, token ) ).Work;
	}

	Prefetched Prefetch( string path, CancellationToken token )
	{
		var entry = new Prefetched();
		entry.Work = DecodeAsync( entry, path, token );
		return entry;
	}

	async Task<ObjectSurface.Decoded> DecodeAsync( Prefetched entry, string path, CancellationToken token )
	{
		try
		{
			var decoded = await OnWorker( () => ObjectSurface.Decode( this, path ), token );
			return token.IsCancellationRequested ? null : decoded;
		}
		catch ( OperationCanceledException )
		{
			return null;
		}
		finally
		{
			entry.Finished = Stopwatch.GetTimestamp();
		}
	}

	/// <summary>
	/// Drop the oldest completed unconsumed entries when the prefetch buffer hits its cap.
	/// </summary>
	void EvictOverflow()
	{
		int target = MaxDecodedEntries * 3 / 4;
		var completed = new List<(string Key, long Finished)>();
		foreach ( var entry in decoding )
		{
			if ( entry.Value.Finished != 0 )
				completed.Add( (entry.Key, entry.Value.Finished) );
		}

		if ( completed.Count == 0 )
			return;

		completed.Sort( ( a, b ) => a.Finished.CompareTo( b.Finished ) );
		bool evicted = false;
		foreach ( var item in completed )
		{
			if ( decoding.Count <= target )
				break;

			evicted |= decoding.TryRemove( item.Key, out _ );
		}

		if ( !evicted )
			return;

		foreach ( var entry in warming )
		{
			if ( entry.Value.IsCompleted )
				warming.TryRemove( entry.Key, out _ );
		}
	}

	/// <summary>
	/// Drop decoded textures that waited too long for an upload, so their pixels don't stay in memory.
	/// A model that does turn up later decodes them again.
	/// </summary>
	void EvictUnclaimed()
	{
		if ( Stopwatch.GetElapsedTime( lastEviction ).TotalSeconds < UnclaimedSeconds )
			return;

		lastEviction = Stopwatch.GetTimestamp();
		bool evicted = false;
		foreach ( var entry in decoding )
		{
			if ( entry.Value.Finished != 0 && Stopwatch.GetElapsedTime( entry.Value.Finished ).TotalSeconds >= UnclaimedSeconds )
				evicted |= decoding.TryRemove( entry.Key, out _ );
		}

		if ( !evicted )
			return;

		// Let finished models warm again, so one drawn later still waits for a worker instead of decoding on this thread.
		foreach ( var entry in warming )
		{
			if ( entry.Value.IsCompleted )
				warming.TryRemove( entry.Key, out _ );
		}
	}

	/// <summary>
	/// Run work on a thread of its own once a decoder is free.
	/// </summary>
	static async Task<T> OnWorker<T>( Func<T> work, CancellationToken token )
	{
		await Decoders.WaitAsync( token );
		try
		{
			token.ThrowIfCancellationRequested();
			return await GameTask.RunInThreadAsync( work );
		}
		finally
		{
			Decoders.Release();
		}
	}

	/// <summary>
	/// A texture a worker finished decoding, handed over once. Null when there is none ready.
	/// In-flight tasks stay registered so they are not duplicated by concurrent prefetches.
	/// </summary>
	ObjectSurface.Decoded TakeDecoded( string path )
	{
		if ( !decoding.TryGetValue( path, out var pending ) || !pending.Work.IsCompleted )
			return null;

		return decoding.TryRemove( path, out pending ) && pending.Work.IsCompletedSuccessfully ? pending.Work.Result : null;
	}
}
