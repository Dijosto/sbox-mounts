await Sandbox.Mounting.Directory.Mount("payday");
var scene=new Scene();
try
{
	using var scope=scene.Push();scene.Enabled=true;
	var roots=new System.Collections.Generic.List<GameObject>();
	for(int i=0;i<40;i++)
	{
		var go=new GameObject(false,"Bounded light"){NetworkMode=NetworkMode.Never};
		var effect=go.Components.Create(TypeLibrary.GetType("Diesel.PaydayEffect"));
		effect.GetType().GetProperty("EffectPath").SetValue(effect,"units/world/props/mansion/man_prop_int_candlestick_3_flame/light");
		go.Enabled=true;roots.Add(go);
	}
	for(int i=0;i<20;i++){scene.GameTick(.02);await Task.Delay(5);}
	int lights=scene.GetAllComponents<PointLight>().Count();
	if(lights==0 || lights>32)throw new Exception($"Light budget failed: {lights}");
	foreach(var root in roots)root.Destroy();
	scene.GameTick(.02);
	if(scene.GetAllComponents<PointLight>().Any())throw new Exception("Destroyed emitters leaked lights.");
	var floor=new GameObject(true,"Floor").AddComponent<BoxCollider>();
	floor.Scale=new Vector3(1000,1000,20);floor.Center=Vector3.Down*10;
	roots.Clear();
	for(int i=0;i<12;i++)
	{
		var go=new GameObject(false,"Collision budget"){NetworkMode=NetworkMode.Never};
		go.WorldPosition=Vector3.Up*100;
		var effect=go.Components.Create(TypeLibrary.GetType("Diesel.PaydayEffect"));
		effect.GetType().GetProperty("EffectPath").SetValue(effect,"effects/particles/environment/sparks_world_col");
		go.Enabled=true;roots.Add(go);
	}
	int peakTraces=0;
	for(int i=0;i<100;i++)
	{
		scene.GameTick(.02);await Task.Delay(2);
		var effects=scene.GetAllObjects(true).SelectMany(g=>g.Components.GetAll()).Where(c=>c.GetType().Name=="PaydayEffect").ToArray();
		int traces=effects.Sum(e=>(int)e.GetType().GetProperty("CollisionTracesThisFrame").GetValue(e));
		peakTraces=Math.Max(peakTraces,traces);
		if(traces>256)throw new Exception($"Scene trace budget exceeded: {traces}");
		if(effects.Sum(e=>(int)e.GetType().GetProperty("ParticleCount").GetValue(e))>2048)throw new Exception("Scene visual budget exceeded.");
	}
	if(peakTraces==0)throw new Exception("Collision budget test never traced.");
	return new{Result="PASS: scene light/trace/visual budgets and teardown",RequestedLights=40,Lights=lights,PeakTraces=peakTraces};
}
finally{scene.Destroy();}
