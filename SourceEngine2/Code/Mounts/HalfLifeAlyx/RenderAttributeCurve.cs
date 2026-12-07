using Sandbox;
using SourceEngine2;

namespace HalfLifeAlyx;

internal sealed class RenderAttributeCurve : Component, IMapInput
{
	public string TargetName { get; private set; }
	string attribute, combo;
	Curve curve;
	TimeSince elapsed;
	bool playing;

	internal static bool Create( GameObject go, MapLoader.ObjectEntry data )
	{
		if ( data.GetString( "attribute_name" ) is not { Length: > 0 } attribute || data.GetCurve( "curve" ) is not { } curve )
			return false;

		var driver = go.AddComponent<RenderAttributeCurve>();
		driver.TargetName = data.TargetName;
		driver.attribute = attribute;
		driver.combo = data.GetString( "active_combo_name" );
		driver.curve = curve;
		return true;
	}

	public void Accept( MapLoader.EntityOutput output )
	{
		if ( output.InputName == "Kill" ) { GameObject.Destroy(); return; }
		if ( output.InputName != "Start" ) return;
		foreach ( var other in Scene.GetAllComponents<RenderAttributeCurve>() )
		{
			if ( other != this && other.playing && other.attribute == attribute ) other.Stop();
		}

		playing = true;
		elapsed = 0;
		if ( !string.IsNullOrEmpty( combo ) ) Scene.RenderAttributes.Set( combo, true );
		Scene.RenderAttributes.Set( attribute, curve.Evaluate( 0 ) );
	}

	protected override void OnUpdate()
	{
		if ( !playing ) return;
		float time = elapsed;
		if ( time > curve.Frames[^1].Time ) { Stop(); return; }
		Scene.RenderAttributes.Set( attribute, curve.Evaluate( time ) );
	}

	protected override void OnDisabled() => Stop();

	void Stop()
	{
		if ( !playing ) return;
		playing = false;
		Scene.RenderAttributes.Set( attribute, 0f );
		if ( !string.IsNullOrEmpty( combo ) ) Scene.RenderAttributes.Set( combo, false );
	}
}
