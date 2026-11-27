var mount=await Sandbox.Mounting.Directory.Mount("payday");
await mount.RefreshInternal();
var results=new System.Collections.Generic.List<object>();
foreach(var path in new[]{
	"effects/particles/environment/sparks_world_col",
	"effects/particles/dest/slghtr_van_junk",
	"effects/particles/character/cigg_trail",
	"units/world/props/mansion/man_prop_int_candlestick_3_flame/light"})
{
	var scene=new Scene();
	try
	{
		using var scope=scene.Push(); scene.Enabled=true;
		var floor=new GameObject(true,"Floor");
		var collider=floor.AddComponent<BoxCollider>(); collider.Scale=new Vector3(1000,1000,20); collider.Center=Vector3.Down*10;
		var surface=new GameObject(true,"Visible floor"); surface.WorldPosition=Vector3.Down*3.2f;
		surface.WorldScale=new Vector3(10,10,.1f); surface.AddComponent<ModelRenderer>().Model=Model.Cube;
		if(path.EndsWith("cigg_trail"))surface.Enabled=false;
		var source=new GameObject(true,"Source"); source.WorldPosition=Vector3.Up*100;
		if(path.EndsWith("/light"))source.WorldPosition=Vector3.Up*10;
		var go=new GameObject(false,"Effect"){NetworkMode=NetworkMode.Never};
		go.WorldPosition=source.WorldPosition;
		var effect=go.Components.Create(TypeLibrary.GetType("Diesel.PaydayEffect")); var type=effect.GetType();
		void Set(string key,object value)=>type.GetProperty(key).SetValue(effect,value);
		int Count(string key)=>(int)type.GetProperty(key).GetValue(effect);
		Set("EffectPath",path); Set("DestroyWhenFinished",false); Set("Source",source);
		go.Enabled=true;
		// Warm asynchronous resources before measuring a short burst. Live clients also
		// tick scenes between awaits; advance the measured simulation synchronously.
		for(int warm=0;warm<20;warm++){scene.GameTick(.01);await Task.Delay(5);}
		effect.Enabled=false;effect.Enabled=true;
		int lights=0,models=0,trails=0,points=0;
		bool captured=false;
		var samples=new System.Collections.Generic.List<string>();
		var camera=new GameObject(true,"Camera").AddComponent<CameraComponent>();
		camera.WorldPosition=new Vector3(140,-180,180); camera.WorldRotation=Rotation.LookAt(source.WorldPosition-camera.WorldPosition);
		camera.BackgroundColor=new Color(.03f,.04f,.06f);
		if(!path.EndsWith("/light"))new GameObject(true,"Sun").AddComponent<DirectionalLight>().WorldRotation=Rotation.From(50,20,0);
		else
		{
			camera.WorldPosition=new Vector3(40,-50,50);
			camera.WorldRotation=Rotation.LookAt(Vector3.Zero-camera.WorldPosition);
		}
		for(int i=0;i<180;i++)
		{
			scene.GameTick(.02);
			lights=Math.Max(lights,Count("LightCount")); models=Math.Max(models,Count("ModelCount"));
			trails=Math.Max(trails,Count("TrailCount")); points=Math.Max(points,Count("TrailPointCount"));
			if(Count("CollisionTracesThisFrame")>64) throw new Exception("Per-emitter trace budget exceeded.");
			if(path.EndsWith("sparks_world_col") && i%20==0)
				samples.Add($"{i}: {Count("ParticleCount")} views, {Count("CollisionTracesThisFrame")} traces, z={scene.GetAllComponents<SpriteRenderer>().Select(r=>r.WorldPosition.z).DefaultIfEmpty().Min()}, floor={scene.Trace.Ray(Vector3.Up*100,Vector3.Down*20).Run().Hit}");
			if(!captured && i>20 && Count("ParticleCount")>0)
			{
				if(path.EndsWith("cigg_trail"))
				{
					var line=scene.GetAllComponents<LineRenderer>().Single();
					var center=(line.VectorPoints.First()+line.VectorPoints.Last())*.5f;
					camera.WorldPosition=center+line.WorldRotation.Up*12;
					camera.WorldRotation=Rotation.LookAt(center-camera.WorldPosition,Vector3.Forward);
				}
				using var image=new Bitmap(900,700); camera.RenderToBitmap(image);
				System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"opencode",$"payday-particle-{path.Split('/').Last()}.png"),image.ToPng());
				captured=true;
			}
		}
		if(path.EndsWith("sparks_world_col") && (Count("CollisionCount")==0 || Count("ChildSpawnCount")==0))
			throw new Exception($"World collision/child effect failed: collisions={Count("CollisionCount")}, children={Count("ChildSpawnCount")}, particles={Count("ParticleCount")}: {string.Join("; ",samples)}");
		if(path.EndsWith("slghtr_van_junk") && (models<3 || models>5 || Count("CollisionCount")==0))
			throw new Exception($"Original model/plane collision failed: models={models}, collisions={Count("CollisionCount")}");
		if(path.EndsWith("cigg_trail") && (trails!=1 || points<1 || points>3)) throw new Exception("Trail history failed.");
		if(path.EndsWith("/light"))
		{
			if(lights!=1) throw new Exception("Original light failed.");
			var light=scene.GetAllComponents<PointLight>().Single();
			var previous=light.WorldPosition;
			source.WorldPosition+=new Vector3(80,20,30);
			scene.GameTick(.02);
			if(light.WorldPosition.Distance(previous+new Vector3(80,20,30))>.1f) throw new Exception("Local light did not follow source.");
		}
		int collisions=Count("CollisionCount");
		if(!path.EndsWith("/light"))
		{
			for(int i=0;i<700;i++)scene.GameTick(.02);
			if(Count("ParticleCount")!=0)throw new Exception("Finite extra visuals did not expire.");
		}
		type.GetMethod("Stop").Invoke(effect,null);
		for(int i=0;i<3;i++) scene.GameTick(.02);
		if(Count("ParticleCount")!=0 || scene.GetAllComponents<PointLight>().Any() || scene.GetAllComponents<LineRenderer>().Any()
			|| scene.GetAllComponents<ModelRenderer>().Any(r=>r.GameObject!=surface) || scene.GetAllComponents<SpriteRenderer>().Any()) throw new Exception("Stop leaked particle visuals.");
		effect.Enabled=true;
		for(int i=0;i<15;i++)scene.GameTick(.02);
		if(Count("ParticleCount")==0) throw new Exception("Restart failed.");
		source.Enabled=false; scene.GameTick(.02); scene.GameTick(.02);
		if(effect.Enabled || Count("ParticleCount")!=0)throw new Exception("Source disable leaked particles.");
		results.Add(new{path,lights,models,trails,points,collisions,Result="PASS"});
	}
	finally{scene.Destroy();}
}
return results;
