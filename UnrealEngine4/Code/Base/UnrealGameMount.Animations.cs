using Sandbox;
using System;
using System.Collections.Generic;
using UnrealEngine4.Formats;

namespace UnrealEngine4.Base;

public abstract partial class UnrealGameMount
{
	// The animation sequences made for each skeleton, by the skeleton's object path.
	readonly Dictionary<string, List<string>> animations = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// The object path inside a reference written as Class'/Package.Object'.
	/// </summary>
	internal static string ReferencePath( string reference )
	{
		if ( reference is null ) return null;
		int open = reference.IndexOf( '\'' ), close = reference.LastIndexOf( '\'' );
		return close > open ? reference[(open + 1)..close] : reference;
	}

	/// <summary>
	/// Gives a model every animation made for its skeleton. The mesh's bones are named in the order the model has them.
	/// </summary>
	void AddAnimations( ModelBuilder builder, UnrealSkeletalMesh mesh, List<int> order )
	{
		string skeletonPath = mesh.Properties.Object( "Skeleton" ).Path;
		if ( skeletonPath is null || !animations.TryGetValue( skeletonPath, out var sequences ) ) return;
		if ( Content.Find( skeletonPath ) is not { } skeletonExport ) return;
		var skeleton = new UnrealSkeleton( skeletonExport );

		// The mesh's bone that each of the skeleton's bones is, by name.
		var byName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < mesh.Bones.Length; i++ ) byName[mesh.Bones[i].Name] = i;
		var meshBone = new int[skeleton.Bones.Length];
		for ( int i = 0; i < meshBone.Length; i++ ) meshBone[i] = byName.GetValueOrDefault( skeleton.Bones[i].Name, -1 );

		var tracks = new int[mesh.Bones.Length];
		foreach ( var path in sequences )
		{
			if ( Content.Find( path ) is not { } export ) continue;
			UnrealAnimation sequence;
			try
			{
				sequence = new UnrealAnimation( export );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{path}: {e.Message}" );
				continue;
			}
			// Keys laid over another pose are no pose of their own.
			if ( !sequence.HasKeys || sequence.FrameCount < 1 || sequence.Additive ) continue;

			Array.Fill( tracks, -1 );
			for ( int track = 0; track < sequence.TrackBones.Length; track++ )
			{
				int bone = sequence.TrackBones[track];
				if ( bone >= 0 && bone < meshBone.Length && meshBone[bone] >= 0 ) tracks[meshBone[bone]] = track;
			}

			float rate = sequence.FrameCount > 1 && sequence.Length > 0 ? (sequence.FrameCount - 1) / sequence.Length : 30;
			var animation = builder.AddAnimation( export.Name, rate );
			Transform[] first = null, last = null;
			for ( int f = 0; f < sequence.FrameCount; f++ )
			{
				var keys = sequence.Sample( f );
				var frame = new Transform[order.Count];
				for ( int i = 0; i < frame.Length; i++ )
				{
					var bone = mesh.Bones[order[i]];
					var key = tracks[order[i]] >= 0 ? keys[tracks[order[i]]] : default;
					frame[i] = new Transform( ToEngine( key.Position ?? bone.Position ), ToEngine( key.Rotation ?? bone.Rotation ), key.Scale ?? bone.Scale );
				}
				animation.AddFrame( frame );
				first ??= frame;
				last = frame;
			}
			// A sequence that ends as it began is one that repeats.
			animation.WithLooping( sequence.FrameCount > 2 && SamePose( first, last ) );
		}
	}

	static bool SamePose( Transform[] a, Transform[] b )
	{
		for ( int i = 0; i < a.Length; i++ )
		{
			if ( a[i].Position.Distance( b[i].Position ) > 0.05f ) return false;
			if ( a[i].Rotation.Distance( b[i].Rotation ) > 2f ) return false;
		}
		return true;
	}
}
