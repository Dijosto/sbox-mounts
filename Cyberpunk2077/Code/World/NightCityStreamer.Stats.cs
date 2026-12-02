using System.Diagnostics;

namespace Cyberpunk2077;

/// <summary>
/// What the streamer spends its time on and how fast it gets through the city, for the overlay.
/// </summary>
public sealed partial class NightCityStreamer
{
	/// <summary>
	/// The parts of a frame's update, in the order they run.
	/// </summary>
	enum Phase { Deciding, Releasing, Reads, Collision, Building, Visibility, Lights, Probes, Water }

	static readonly string[] PhaseNames = ["deciding", "releasing", "reads", "collision", "building", "visibility", "lights", "probes", "water"];

	/// <summary>
	/// A figure's recent average, and its worst over the last couple of seconds.
	/// </summary>
	sealed class RollingStat
	{
		const double Smoothing = 0.05;
		const float PeakWindow = 2;

		double _windowPeak;
		double _lastPeak;
		TimeSince _sinceWindow;

		public double Average { get; private set; }
		public double Peak => Math.Max( _lastPeak, _windowPeak );

		public void Add( double value )
		{
			Average += (value - Average) * Smoothing;
			_windowPeak = Math.Max( _windowPeak, value );

			if ( _sinceWindow < PeakWindow ) return;
			_lastPeak = _windowPeak;
			_windowPeak = 0;
			_sinceWindow = 0;
		}
	}

	/// <summary>
	/// Events per second, counted over the last second.
	/// </summary>
	sealed class Rate
	{
		int _count;
		TimeSince _since;

		public float PerSecond { get; private set; }

		public void Add() => _count++;

		public void Update()
		{
			if ( _since < 1 ) return;
			PerSecond = _count / _since;
			_count = 0;
			_since = 0;
		}
	}

	readonly RollingStat _frameStat = new();
	readonly RollingStat _streamStat = new();
	readonly RollingStat[] _phaseStats = [.. PhaseNames.Select( _ => new RollingStat() )];
	readonly RollingStat _readStat = new();
	readonly RollingStat _buildStat = new();
	readonly Rate _builtRate = new();
	readonly Rate _releasedRate = new();
	double _phaseStart;

	/// <summary>
	/// The sector that took longest to build lately: its main thread time over every frame it was built across.
	/// </summary>
	(string Name, double Ms, int Placements, TimeSince Since) _slowest;

	/// <summary>
	/// Seconds a slowest sector is kept before a faster one can take its place.
	/// </summary>
	const float SlowestKept = 10;

	/// <summary>
	/// Time the phase that just finished.
	/// </summary>
	void Mark( Phase phase )
	{
		var now = _frame.Elapsed.TotalMilliseconds;
		_phaseStats[(int)phase].Add( now - _phaseStart );
		_phaseStart = now;
	}

	void RecordFrame( double frameLength )
	{
		_frameStat.Add( frameLength );
		_streamStat.Add( _lastFrameMs );
		_builtRate.Update();
		_releasedRate.Update();
	}

	void RecordBuilt( StreamedSector sector )
	{
		_builtRate.Add();
		_buildStat.Add( sector.BuildMs );
		if ( sector.Reading is { IsCompletedSuccessfully: true } reading )
			_readStat.Add( reading.Result.ReadMs );

		if ( _slowest.Name is not null && sector.BuildMs <= _slowest.Ms && _slowest.Since < SlowestKept ) return;

		var content = sector.Reading is { IsCompletedSuccessfully: true } done ? done.Result.Content : null;
		_slowest = (content?.Name ?? sector.Sector.Source.Sector?.ToString(), sector.BuildMs, content?.Meshes.Count ?? 0, 0);
	}

	static double ElapsedMs( long started ) => Stopwatch.GetElapsedTime( started ).TotalMilliseconds;
}
