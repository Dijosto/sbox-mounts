using Sandbox;
using System;

namespace SourceEngine2;

internal interface IMapInput
{
	string TargetName { get; }
	void Accept( MapLoader.EntityOutput output );
}

internal static class MapOutputs
{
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
