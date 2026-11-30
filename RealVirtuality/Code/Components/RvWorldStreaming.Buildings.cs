using System.Diagnostics;

namespace RealVirtuality;

public sealed partial class RvWorldStreaming
{
	readonly Dictionary<Vector2Int, HashSet<string>> buildingPaths = [];
	readonly Queue<Vector2Int> upcomingBuildings = [];
	readonly HashSet<Vector2Int> preparedBuildingCells = [];
	readonly List<(float Distance, Vector2Int Key)> buildingCandidates = [];
	readonly Dictionary<string, IEnumerator<bool>> buildingJobs = [];
	readonly HashSet<string> finishedBuildings = [];
	string backgroundBuilding;

	// Prepare one speculative model at a time. A visible cell or collision neighborhood
	// can advance its own model immediately, sharing any work already started for it.
	void AdvanceBuildingPrefetch()
	{
		var start = Stopwatch.GetTimestamp();
		while ( Stopwatch.GetElapsedTime( start ).TotalMilliseconds < 1 )
		{
			// Finish an interrupted demand load even if the camera has since moved away.
			backgroundBuilding ??= buildingJobs.Keys.FirstOrDefault();
			if ( backgroundBuilding is null )
			{
				if ( !upcomingBuildings.TryPeek( out var cell ) )
					return;
				backgroundBuilding = buildingPaths[cell].FirstOrDefault( path => !finishedBuildings.Contains( path ) );
				if ( backgroundBuilding is null )
				{
					preparedBuildingCells.Add( cell );
					upcomingBuildings.Dequeue();
					continue;
				}
			}

			if ( !AdvanceBuilding( backgroundBuilding ) )
				return;
			backgroundBuilding = null;
		}
	}

	bool AdvanceBuilding( string path )
	{
		if ( finishedBuildings.Contains( path ) )
			return true;

		if ( !buildingJobs.TryGetValue( path, out var job ) )
		{
			if ( MountUtility.FindLoader( path ) is ModelLoader loader && !loader.BuildingReady )
				buildingJobs[path] = job = loader.PrefetchBuilding().GetEnumerator();
		}

		if ( job is not null )
		{
			try
			{
				var start = Stopwatch.GetTimestamp();
				while ( job.MoveNext() )
					if ( !job.Current || Stopwatch.GetElapsedTime( start ).TotalMilliseconds >= 1 )
						return false;
			}
			catch ( Exception error )
			{
				Log.Warning( $"Prefetch failed for {path}: {error.GetBaseException().Message}" );
			}
			job.Dispose();
			buildingJobs.Remove( path );
		}
		// Failed preparations fall back to the ordinary mounted resource load.
		finishedBuildings.Add( path );
		return true;
	}
}
