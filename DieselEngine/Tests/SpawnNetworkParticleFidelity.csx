if(!Networking.IsActive || !Networking.IsHost)throw new Exception("Requires connected test host.");
await Sandbox.Mounting.Directory.Mount("payday");
var scene=Game.ActiveScene??throw new Exception("No live scene.");
using var scope=scene.Push();
var floor=new GameObject(true,"PAYDAY fidelity floor");
floor.WorldPosition=Vector3.Up*1000;
var collider=floor.AddComponent<BoxCollider>();
collider.Scale=new Vector3(1000,1000,20);
collider.Center=Vector3.Down*10;
floor.NetworkSpawn();
var source=new GameObject(true,"PAYDAY fidelity source");
source.WorldPosition=Vector3.Up*1100;
source.NetworkSpawn();
var roots=new System.Collections.Generic.List<Guid>();
foreach(var path in new[]{
	"effects/particles/environment/sparks_world_col",
	"effects/particles/dest/slghtr_van_junk",
	"effects/particles/character/cigg_trail",
	"units/world/props/mansion/man_prop_int_candlestick_3_flame/light"})
{
	var go=new GameObject(false,"PAYDAY fidelity "+path.Split('/').Last());
	go.WorldPosition=source.WorldPosition;
	var effect=go.Components.Create(TypeLibrary.GetType("Diesel.PaydayEffect"));
	var type=effect.GetType();
	type.GetProperty("EffectPath").SetValue(effect,path);
	type.GetProperty("DestroyWhenFinished").SetValue(effect,false);
	type.GetProperty("Source").SetValue(effect,source);
	go.Enabled=true;go.NetworkSpawn();
	roots.Add(go.Id);
}
return new{Source=source.Id,Effects=roots};
