namespace Cyberpunk2077;

/// <summary>
/// The view model's bob with the holder's stride and its lag behind where they look, as the sandbox's own view models
/// move: on top of the game's clips, whose movement loops only stir the hands. Off when the sandbox's view bobbing
/// preference is.
/// </summary>
internal sealed class ViewModelMotion
{
	/// <summary>
	/// How far a pair of steps carries the holder, inches; the bob rises once a step and sways once a pair.
	/// </summary>
	const float StrideLength = 288;

	/// <summary>
	/// How far behind the view the model trails, seconds.
	/// </summary>
	const double LagTime = 0.1;

	/// <summary>
	/// How much of the bob and the lag stay with the sights raised.
	/// </summary>
	const float AimBobScale = 0.15f;
	const float AimLagScale = 0.3f;

	float _stride;
	readonly List<(double Time, Rotation Facing)> _history = [];

	/// <summary>
	/// The model's offset from the view, in the view's space.
	/// </summary>
	/// <param name="aim">How far the sights are raised, 0 to 1.</param>
	public Transform Offset( PlayerController holder, Rotation view, float aim )
	{
		if ( holder.ThirdPerson || !ViewBobbing )
		{
			_history.Clear();
			return Transform.Zero;
		}

		var (position, rotation) = Bob( holder, view, MathX.Lerp( 1, AimBobScale, aim ) );
		position += Lag( view ) * MathX.Lerp( 1, AimLagScale, aim );
		return new Transform( position, rotation );
	}

	/// <summary>
	/// The weapon rises on each step and sways sideways once a pair of steps, more the faster the holder goes, up to
	/// their walk: a sprint's own clip moves it from there.
	/// </summary>
	(Vector3 Position, Rotation Rotation) Bob( PlayerController holder, Rotation view, float scale )
	{
		var speed = holder.IsAirborne ? 0 : MathF.Min( holder.Velocity.WithZ( 0 ).Length, holder.WalkSpeed );
		_stride = (_stride + speed * Time.Delta) % StrideLength;

		var phase = MathF.Tau * _stride / StrideLength;
		var amplitude = speed * 0.005f * scale;
		var vertical = amplitude * (0.3f + 0.7f * MathF.Sin( phase * 2 ));
		var lateral = amplitude * (0.3f + 0.7f * MathF.Sin( phase ));

		// The lift stays upright when looking up or down
		var up = view.Inverse * Vector3.Up;
		var position = (Vector3.Forward + up) * (vertical * 0.1f) + Vector3.Right * (lateral * 0.8f);
		return (position, new Angles( -vertical * 0.4f, -lateral * 0.3f, vertical * 0.5f ).ToRotation());
	}

	/// <summary>
	/// Where the view pointed a moment ago, as an offset: turning leaves the model behind, and it catches up once the
	/// view stops. Sampled at a fixed delay, so it's the same at any frame rate.
	/// </summary>
	Vector3 Lag( Rotation view )
	{
		var now = Time.NowDouble;
		if ( _history.Count > 0 && now < _history[^1].Time ) _history.Clear();

		if ( _history.Count > 0 && now == _history[^1].Time ) _history[^1] = (now, view);
		else _history.Add( (now, view) );

		// Keep the frames either side of the sample
		var sample = now - LagTime;
		var first = 0;
		while ( first + 1 < _history.Count && _history[first + 1].Time <= sample ) first++;
		if ( first > 0 ) _history.RemoveRange( 0, first );

		var (olderTime, past) = _history[0];
		if ( _history.Count > 1 && sample > olderTime )
		{
			var (newerTime, newer) = _history[1];
			past = Rotation.Slerp( past, newer, (float)((sample - olderTime) / (newerTime - olderTime)) );
		}

		var turn = view.Angles() - past.Angles();
		return (Vector3.Forward - turn.ToRotation().Forward) * 1.5f;
	}

	/// <summary>
	/// The sandbox's view bobbing preference, where the game has one; on otherwise.
	/// </summary>
	static bool ViewBobbing => TypeLibrary.GetType( "GamePreferences" )?.GetProperty( "ViewBobbing" )?.GetValue( null ) is not false;
}
