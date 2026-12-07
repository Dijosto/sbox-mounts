using Sandbox;
using SourceEngine2;

namespace CounterStrike2;

internal sealed class MapParticle : Component, IMapInput
{
	string path;
	bool emitting;
	GameObject instance;
	public string TargetName { get; private set; }

	public static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		if ( data.GetString( "effect_name" ) is not { Length: > 0 } effect ) return false;
		var component = go.AddComponent<MapParticle>();
		component.TargetName = data.TargetName;
		component.path = $"mount://cs2/{effect}.prefab";
		if ( data.GetValue<bool>( "start_active" ) ) component.StartEffect();
		return true;
	}

	void StartEffect()
	{
		if ( emitting ) return;
		emitting = true;
		if ( !instance.IsValid() )
		{
			if ( PrefabFile.Load( path ) is { } prefab )
				instance = GameObject.Clone( prefab, global::Transform.Zero, GameObject );
			return;
		}
		foreach ( var emitter in instance.GetComponentsInChildren<ParticleEmitter>( true ) )
			emitter.Enabled = true;
	}

	void IMapInput.Accept( MapLoader.EntityOutput output )
	{
		switch ( output.InputName )
		{
			case "Start":
				StartEffect();
				break;
			case "Stop":
				emitting = false;
				if ( instance.IsValid() )
					foreach ( var emitter in instance.GetComponentsInChildren<ParticleEmitter>() )
						emitter.Enabled = false;
				break;
			case "StopDestroyImmediately":
				emitting = false;
				instance?.Destroy();
				instance = null;
				break;
		}
	}
}
