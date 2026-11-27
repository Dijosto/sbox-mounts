var mount=await Sandbox.Mounting.Directory.Mount("payday");
var model=await ResourceLibrary.LoadAsync<Model>("mount://payday/characters/swat.model.vmdl");
if(model is null)throw new Exception("Missing attachment test rig.");
var scene=new Scene();
try
{
	using var scope=scene.Push(); scene.Enabled=true;
	var source=new GameObject(true,"Animated source");
	source.WorldPosition=new Vector3(200,50,100);
	var renderer=source.AddComponent<SkinnedModelRenderer>(); renderer.Model=model; renderer.UseAnimGraph=false;
	var go=new GameObject(false,"Attached effect"){NetworkMode=NetworkMode.Never};
	var effect=go.Components.Create(TypeLibrary.GetType("Diesel.PaydayEffect")); var type=effect.GetType();
	void Set(string key,object value)=>type.GetProperty(key).SetValue(effect,value);
	Set("EffectPath","units/world/props/mansion/man_prop_int_candlestick_3_flame/light");
	Set("Source",source); Set("SourceRenderer",renderer); Set("SourceAttachment","Hips");
	Set("AttachmentOffset",new Transform(new Vector3(4,7,9)));
	go.Enabled=true;
	for(int i=0;i<20;i++){scene.GameTick(.02);await Task.Delay(5);}
	var bone=model.Bones.GetBone("Hips");
	var positions=new System.Collections.Generic.List<Vector3>();
	for(int i=0;i<4;i++)
	{
		renderer.SetBoneTransform(bone,new Transform(new Vector3(i*15,0,40+i*10),Rotation.FromYaw(i*30)));
		for(int tick=0;tick<4;tick++)scene.GameTick(.02);
		if(!renderer.TryGetBoneTransform("Hips",out var current))throw new Exception("Missing live bone.");
		var expected=current.ToWorld(new Transform(new Vector3(4,7,9)));
		if(go.WorldPosition.Distance(expected.Position)>.01f)throw new Exception("Effect used rest pose instead of animated attachment.");
		positions.Add(go.WorldPosition);
	}
	if(positions[0].Distance(positions[^1])<20)throw new Exception("Attachment test did not move.");
	source.Destroy(); scene.GameTick(.02);scene.GameTick(.02);
	if(scene.GetAllComponents<PointLight>().Any())throw new Exception("Destroyed rig leaked attached light.");
	return new{Result="PASS: live bone translation/rotation, local offset and source destruction",Positions=positions};
}
finally{scene.Destroy();}
