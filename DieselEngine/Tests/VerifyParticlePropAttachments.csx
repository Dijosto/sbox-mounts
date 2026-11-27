await Sandbox.Mounting.Directory.Mount("payday");
var model=await ResourceLibrary.LoadAsync<Model>("mount://payday/units/vehicles/animated_cars/vehicle_street_getaway_event_van/vehicle_street_getaway_event_van.unit.vmdl");
var scene=new Scene();
try
{
	using var scope=scene.Push();scene.Enabled=true;
	var source=new GameObject(true,"Animated van");
	var renderer=source.AddComponent<SkinnedModelRenderer>();renderer.Model=model;
	var animation=source.Components.Create(TypeLibrary.GetType("Diesel.PaydayScriptedProp"));
	var animationType=animation.GetType();
	animationType.GetProperty("Renderer").SetValue(animation,renderer);
	for(int i=0;i<5;i++)scene.GameTick(.02);
	Transform Pose(string name)
	{
		object[] values={name,Transform.Zero};
		if(!(bool)animationType.GetMethod("TryGetAttachment").Invoke(animation,values))throw new Exception($"Missing animated node {name}");
		return (Transform)values[1];
	}
	var original=model.Bones.AllBones.ToDictionary(b=>b.Name,b=>Pose(b.Name));
	animationType.GetProperty("Cycle").SetValue(animation,.75f);
	for(int i=0;i<5;i++)scene.GameTick(.02);
	string moving=original.Keys.First(n=>Pose(n).Position.Distance(original[n].Position)>10);
	var go=new GameObject(false,"Attached light");
	var effect=go.Components.Create(TypeLibrary.GetType("Diesel.PaydayEffect"));var type=effect.GetType();
	type.GetProperty("EffectPath").SetValue(effect,"units/world/props/mansion/man_prop_int_candlestick_3_flame/light");
	type.GetProperty("Source").SetValue(effect,source);
	type.GetProperty("SourceAnimation").SetValue(effect,animation);
	type.GetProperty("SourceAttachment").SetValue(effect,moving);
	go.Enabled=true;
	for(int i=0;i<10;i++){scene.GameTick(.02);await Task.Delay(3);}
	var first=go.WorldPosition;
	animationType.GetProperty("Cycle").SetValue(animation,.25f);
	for(int i=0;i<5;i++)scene.GameTick(.02);
	if(go.WorldPosition.Distance(Pose(moving).Position)>.01f || go.WorldPosition.Distance(first)<10)
		throw new Exception("Effect failed to track the authored prop timeline.");
	source.Destroy();scene.GameTick(.02);scene.GameTick(.02);
	if(scene.GetAllComponents<PointLight>().Any())throw new Exception("Destroyed animated prop leaked effect lights.");
	return new{Result="PASS: original embedded prop timeline attachment and source cleanup",Node=moving};
}
finally{scene.Destroy();}
