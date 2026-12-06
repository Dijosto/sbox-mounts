using Sandbox;
using System;
using System.Linq;

namespace CounterStrike2;

internal interface IMapInput
{
	string TargetName { get; }
	void Accept( MapLoader.EntityOutput output );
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

	protected override void OnStart() => Fire( this, outputs );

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
			if ( sender is IMapInput target ) target.Accept( output );
			return;
		}

		var map = sender.GameObject.GetComponentInParent<MapInstance>();
		if ( !map.IsValid() ) return;
		foreach ( var target in map.GetComponentsInChildren<IMapInput>() )
		{
			if ( string.Equals( target.TargetName, output.TargetName, StringComparison.OrdinalIgnoreCase ) )
				target.Accept( output );
		}
	}
}
