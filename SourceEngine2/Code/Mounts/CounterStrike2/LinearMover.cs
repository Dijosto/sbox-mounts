using Sandbox;
using System;
using System.Linq;

namespace CounterStrike2;

[Hide]
public class MovementTarget : Component
{
	internal string TargetName { get; set; }

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		if ( string.IsNullOrEmpty( data.TargetName ) ) return false;
		go.AddComponent<MovementTarget>().TargetName = data.TargetName;
		return true;
	}
}

[Hide]
public sealed class MapSpawnOutputs : Component
{
	MapLoader.EntityOutput[] outputs;

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var outputs = data.GetOutputs( "OnMapSpawn" ).ToArray();
		if ( outputs.Length == 0 ) return false;
		go.AddComponent<MapSpawnOutputs>().outputs = outputs;
		return true;
	}

	protected override void OnStart() => LinearMover.Fire( this, outputs );
}

[Hide]
public sealed class LinearMover : MovementTarget
{
	Vector3 closed, open;
	Vector3? destination;
	float speed;
	MapLoader.EntityOutput[] fullyOpen, fullyClosed;

	internal new static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		if ( (data.GetValue<int>( "spawnflags" ) & 8) == 0 ) return false;

		var mover = go.AddComponent<LinearMover>();
		mover.TargetName = data.TargetName;
		var offset = data.GetValue<Angles>( "movedir" ).ToRotation().Forward * data.GetValue( "movedistance", 100f );
		var fraction = Math.Clamp( data.GetValue<float>( "startposition" ), 0, 1 );
		var authored = data.GetValue<int>( "authoredposition" ) switch { 1 => 1, 2 => 0, _ => fraction };
		mover.closed = go.LocalPosition - offset * authored;
		mover.open = mover.closed + offset;
		go.LocalPosition = mover.closed + offset * fraction;
		mover.speed = data.GetValue( "speed", 100f );
		mover.fullyOpen = data.GetOutputs( "OnFullyOpen" ).ToArray();
		mover.fullyClosed = data.GetOutputs( "OnFullyClosed" ).ToArray();
		// Let the map loader create the brush's ordinary render component.
		return false;
	}

	protected override void OnUpdate()
	{
		if ( destination is not { } end || speed <= 0 ) return;
		var delta = end - LocalPosition;
		var step = speed * Time.Delta;
		if ( delta.Length > step )
		{
			LocalPosition += delta.Normal * step;
			return;
		}

		LocalPosition = end;
		destination = null;
		Fire( this, end == open ? fullyOpen : fullyClosed );
	}

	internal static void Fire( Component sender, MapLoader.EntityOutput[] outputs )
	{
		for ( int i = 0; i < outputs.Length; i++ )
		{
			var output = outputs[i];
			if ( output.TimesToFire == 0 ) continue;
			if ( output.TimesToFire > 0 ) outputs[i] = output with { TimesToFire = output.TimesToFire - 1 };
			if ( output.Delay > 0 ) sender.Invoke( output.Delay, () => Dispatch( sender, output ) );
			else Dispatch( sender, output );
		}
	}

	static void Dispatch( Component sender, MapLoader.EntityOutput output )
	{
		if ( output.TargetName == "!self" )
		{
			if ( sender is LinearMover mover ) mover.Accept( output );
			return;
		}

		var map = sender.GameObject.GetComponentInParent<MapInstance>();
		if ( !map.IsValid() ) return;
		foreach ( var mover in map.GetComponentsInChildren<LinearMover>() )
		{
			if ( string.Equals( mover.TargetName, output.TargetName, StringComparison.OrdinalIgnoreCase ) )
				mover.Accept( output );
		}
	}

	void Accept( MapLoader.EntityOutput output )
	{
		switch ( output.InputName )
		{
			case "Open":
				if ( LocalPosition != open ) destination = open;
				break;
			case "Close":
				if ( LocalPosition != closed ) destination = closed;
				break;
			case "TeleportToTarget":
				var map = GameObject.GetComponentInParent<MapInstance>();
				if ( !map.IsValid() ) break;
				foreach ( var target in map.GetComponentsInChildren<MovementTarget>() )
				{
					if ( !string.Equals( target.TargetName, output.Parameter, StringComparison.OrdinalIgnoreCase ) ) continue;
					WorldPosition = target.WorldPosition;
					break;
				}
				break;
		}
	}
}
