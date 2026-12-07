using Sandbox;
using System.Collections.Generic;

namespace Unity.Base;

/// <summary>
/// Plays a model's clips one after another, as a Unity animator's states lead from one to the next by themselves: a map's
/// intro once, then the pose it ends in. Each clip plays its <see cref="ExitTimes"/> of its length before the next; the
/// last plays on, looping if its clip loops and otherwise holding its end, unless the steps go round from <see cref="RepeatFrom"/>.
/// </summary>
[Title( "Clip Sequence" ), Category( "Unity" ), Icon( "playlist_play" )]
public sealed class UnityClipSequence : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public List<string> Clips { get; set; } = [];
	[Property] public List<float> Speeds { get; set; } = [];

	/// <summary>How many of its clip's lengths each step plays before the next; the last one's only counts when the steps go round.</summary>
	[Property] public List<float> ExitTimes { get; set; } = [];

	[Property] public List<bool> Loops { get; set; } = [];

	/// <summary>The step played again after the last, going round (-1: the last plays on).</summary>
	[Property] public int RepeatFrom { get; set; } = -1;

	bool Repeats => RepeatFrom >= 0 && RepeatFrom < Clips.Count;

	int step = -1;
	float played;

	protected override void OnEnabled()
	{
		step = -1;
		Begin( 0 );
	}

	protected override void OnUpdate()
	{
		bool last = step == Clips.Count - 1;
		if ( !Renderer.IsValid() || step < 0 || step >= Clips.Count || (last && !Repeats) ) return;

		played += Time.Delta * Speed( step );
		float length = Renderer.Sequence.Duration;
		float exit = step < ExitTimes.Count ? ExitTimes[step] : 1;
		if ( length > 0 && played >= exit * length ) Begin( last ? RepeatFrom : step + 1 );
	}

	void Begin( int next )
	{
		if ( !Renderer.IsValid() || next >= Clips.Count ) return;

		step = next;
		played = 0;
		bool last = next == Clips.Count - 1 && !Repeats;
		bool loops = next < Loops.Count && Loops[next];

		// A step that plays past its clip's end before the next has to loop to get there.
		Renderer.Sequence.Looping = loops && (last || (next < ExitTimes.Count && ExitTimes[next] > 1));
		Renderer.Sequence.PlaybackRate = Speed( next );
		Renderer.Sequence.Name = Clips[next];
		// (a one-frame pose has no length to be at the start of)
		if ( Renderer.Sequence.Duration > 0 ) Renderer.Sequence.Time = 0;
	}

	float Speed( int index ) => index < Speeds.Count && Speeds[index] > 0 ? Speeds[index] : 1;
}
