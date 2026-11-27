var deadline = DateTime.UtcNow.AddSeconds(90);
while ( Surface.FindByName("default") is null )
{
	if(DateTime.UtcNow > deadline) throw new Exception("Core resources not ready.");
	await Task.Delay(100,cancellationToken);
}
var mount = await Sandbox.Mounting.Directory.Mount( "payday" );
var prefabs = mount.GetAll( Sandbox.Mounting.ResourceType.PrefabFile ).Where( r=>r.Path.Contains("/entities/npcs/") ).ToArray();
var results = new System.Collections.Generic.List<object>();
foreach ( var prefab in prefabs )
{
	if ( await ResourceLibrary.LoadAsync<PrefabFile>( prefab.Path ) is null ) throw new Exception($"Missing prefab {prefab.Path}");
	var scene = new Scene();
	try
	{
		using var scope = scene.Push();
		scene.Enabled = true;
		var ground = new GameObject( true, "Floor" );
		var collider = ground.AddComponent<BoxCollider>(); collider.Scale = new Vector3( 2000, 2000, 20 ); collider.Center = Vector3.Down * 10;
		var root = GameObject.GetPrefab( prefab.Path ).Clone( new Vector3( 0, 0, 100 ) );
		var npc = root.GetComponent<Sandbox.Npcs.BaseNpc>();
		if ( npc is null ) throw new Exception($"Missing NPC {prefab.Path}");
		for ( int i=0;i<20;i++ ) { scene.GameTick(.02); await Task.Delay(5); }
		var renderer = npc.Renderer;
		if ( renderer is null ) throw new Exception($"Missing NPC renderer {prefab.Path}");
		var model = renderer.Model;
		var positions = new System.Collections.Generic.Dictionary<string,Vector3>();
		foreach(var name in new[]{"Hips","Neck","Spine","Spine1","Spine2","LeftArm","LeftForeArm","RightArm","RightForeArm","LeftUpLeg","LeftLeg","RightUpLeg","RightLeg"})
			if (renderer.TryGetBoneTransform(name,out var pose)) positions[name]=pose.Position;
			else throw new Exception($"Missing bone {prefab.Path}/{name}");
		((Component.IDamageable)npc).OnDamage(new DamageInfo { Damage=100000, Position=root.WorldPosition, Tags=new TagSet(["explosion"]) });
		var ragdoll = scene.GetAllComponents<ModelPhysics>().SingleOrDefault(p=>p.Model==model);
		if(ragdoll is null || ragdoll.Bodies.Count!=13) throw new Exception($"Missing authored death ragdoll {prefab.Path}");
		if(ragdoll.Joints.Count!=12) throw new Exception($"Missing death joints {prefab.Path}");
		var bodies=ragdoll.Bodies.Select(b=>b.Component.PhysicsBody).ToArray();
		foreach(var entry in ragdoll.Bodies)
		{
			string name=model.Bones.AllBones[entry.Bone].Name;
			if(!positions.TryGetValue(name,out var before) || entry.Component.WorldPosition.Distance(before)>1)
				throw new Exception($"Death pose popped: {prefab.Path}/{name}: {entry.Component.WorldPosition.Distance(before)}");
		}
		float initialHeight = bodies.Average(b=>b.Position.z);
		for(int i=0;i<360;i++) scene.GameTick(1f/60);
		if(bodies.Average(b=>b.Position.z)>initialHeight-30) throw new Exception($"Death ragdoll did not fall: {prefab.Path}");
		if(bodies.Any(b=>!b.Position.IsFinite) || BBox.FromPoints(bodies.Select(b=>b.Position)).Size.Length>180)
			throw new Exception($"Unstable death ragdoll: {prefab.Path}");
		if(prefab.Path.Contains("/swat.prefab"))
		{
			var camera=new GameObject(true,"Camera").AddComponent<CameraComponent>();
			var center=BBox.FromPoints(bodies.Select(b=>b.Position)).Center;
			camera.WorldPosition=center+new Vector3(100,-110,85); camera.WorldRotation=Rotation.LookAt(center-camera.WorldPosition);
			camera.BackgroundColor=new Color(.08f,.1f,.13f);
			new GameObject(true,"Light").AddComponent<DirectionalLight>().WorldRotation=Rotation.From(50,20,0);
			using var bitmap=new Bitmap(900,700); camera.RenderToBitmap(bitmap);
			System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"opencode","payday-ragdoll-swat.png"),bitmap.ToPng());
		}
		results.Add(new { prefab.Path, Bodies=bodies.Length, Joints=ragdoll.Joints.Count, Result="PASS" });
	}
	finally {scene.Destroy();}
}
return results;
