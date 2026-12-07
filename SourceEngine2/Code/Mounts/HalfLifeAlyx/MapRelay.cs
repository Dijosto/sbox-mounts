using Sandbox;
using SourceEngine2;
using System.Linq;

namespace HalfLifeAlyx;

internal sealed class MapRelay : Component, IMapInput
{
	public string TargetName { get; private set; }
	MapLoader.EntityOutput[] outputs;
	bool disabled, once, spent, fastRetrigger, firing;
	float lastOutputDelay;
	TimeUntil ready;

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		var outputs = data.GetOutputs( "OnTrigger" ).ToArray();
		if ( outputs.Length == 0 ) return false;

		var relay = go.AddComponent<MapRelay>();
		relay.TargetName = data.TargetName;
		relay.outputs = outputs;
		relay.disabled = data.GetValue<bool>( "startdisabled" );
		relay.once = data.GetValue<bool>( "triggeronce" );
		relay.fastRetrigger = data.GetValue<bool>( "fastretrigger" );
		relay.lastOutputDelay = outputs.Max( x => x.Delay );
		return true;
	}

	public void Accept( MapLoader.EntityOutput output )
	{
		switch ( output.InputName )
		{
			case "Enable": disabled = false; break;
			case "Disable": disabled = true; break;
			case "Toggle": disabled = !disabled; break;
			case "Trigger": Trigger(); break;
		}
	}

	void Trigger()
	{
		if ( disabled || spent || firing || (!fastRetrigger && !ready) ) return;
		firing = true;
		try
		{
			spent = once;
			ready = lastOutputDelay;
			MapOutputs.Fire( this, outputs );
		}
		finally { firing = false; }
	}
}
