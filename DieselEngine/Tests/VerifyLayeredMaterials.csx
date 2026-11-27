// GPU assertions use unlit output to isolate imported blend math from scene lighting.
var deadline=DateTime.UtcNow.AddSeconds(120);
while(Surface.FindByName("default") is null)
{
	if(DateTime.UtcNow>deadline) throw new Exception("Core resources are not ready.");
	await Task.Delay(100,cancellationToken);
}
var scene = new Scene();
var owned = new System.Collections.Generic.List<Texture>();
try
{
	using var scope = scene.Push();
	scene.Enabled = true;
	Texture Solid(Color color)
	{
		var texture=Texture.Create(1,1).WithData(new Color32[]{color}).Finish();
		owned.Add(texture); return texture;
	}
	var material=Material.Create($"layer-test-{Guid.NewGuid()}", "shaders/diesel/surface.shader");
	material.Set("g_flBackdrop",1f);
	material.Set("g_flGroundBlend",1f);
	material.Set("g_tDiffuse",Solid(Color.Blue));
	material.Set("g_tBlendDiffuse",Solid(new Color(0,1,1,1)));
	material.Set("g_tBlendMask",Solid(Color.Red));
	material.SetFeature("F_RENDER_BACKFACES",1);
	var vertices=new Vertex[]
	{
		new(new Vector3(-100,-100,0),Vector3.Up,Vector3.Forward,new Vector2(0,0)),
		new(new Vector3(100,-100,0),Vector3.Up,Vector3.Forward,new Vector2(1,0)),
		new(new Vector3(100,100,0),Vector3.Up,Vector3.Forward,new Vector2(1,1)),
		new(new Vector3(-100,100,0),Vector3.Up,Vector3.Forward,new Vector2(0,1))
	};
	for(int i=0;i<vertices.Length;i++) vertices[i].Color=new Color(1,0,0,.5f);
	var mesh=new Mesh(material);
	mesh.CreateVertexBuffer<Vertex>(vertices.Length,vertices.AsSpan());
	mesh.CreateIndexBuffer(6,new int[]{0,1,2,0,2,3}.AsSpan());
	var model=Model.Builder.AddMesh(mesh).Create();
	new GameObject(true,"Test surface").AddComponent<ModelRenderer>().Model=model;
	var camera=new GameObject(true,"Camera").AddComponent<CameraComponent>();
	camera.WorldPosition=new Vector3(0,0,150);
	camera.WorldRotation=Rotation.LookAt(Vector3.Down,Vector3.Forward);
	camera.BackgroundColor=Color.Black;
	Color Capture(string label)
	{
		scene.GameTick(.02);
		using var image=new Bitmap(256,256);
		camera.RenderToBitmap(image);
		System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"opencode",$"payday-layer-{label}.png"),image.ToPng());
		return image.GetPixel(128,128);
	}
	material.Set("g_flBlendTintSecond",1f);
	var separate=Capture("separate-mask");
	if(separate.b<.1f || separate.r>separate.b*.25f) throw new Exception($"Separate mask must use green, not red: {separate}");
	material.Set("g_flBlendMaskInAlpha",1f);
	var tint=Capture("encoded-tint");
	if(tint.r<.1f || tint.b>tint.r*.25f || tint.g>tint.r*.25f) throw new Exception($"Encoded layer tint failed: {tint}");
	// A zero layer alpha selects the base even though the base itself has alpha one.
	material.Set("g_tBlendDiffuse",Solid(new Color(0,1,1,0)));
	var alpha=Capture("layer-alpha");
	if(alpha.b<.1f || alpha.r>alpha.b*.25f) throw new Exception($"Blend mask must use layer0 alpha: {alpha}");
	material.Set("g_flBlendMaskInAlpha",0f);
	material.Set("g_tBlendDiffuse",Solid(Color.White));
	material.Set("g_tBlendMask",Solid(Color.Green));
	var separateTint=Capture("separate-tint");
	if(separateTint.r<.8f || separateTint.g>.2f) throw new Exception($"Separate tint mask failed: {separateTint}");
	var atlasPixels=Enumerable.Range(0,64*64).Select(i=>(Color32)(i%64<10 ? Color.Red : Color.Green)).ToArray();
	var atlas=Texture.Create(64,64).WithData(atlasPixels).Finish(); owned.Add(atlas);
	material.Set("g_tDiffuse",atlas);
	material.Set("g_flGroundBlend",0f);
	for(int i=0;i<vertices.Length;i++) vertices[i].TexCoord0=new Vector2(.145f,.145f);
	mesh.SetVertexBufferData<Vertex>(vertices.AsSpan());
	var untiled=Capture("untiled");
	material.Set("g_flPixelTile",1f);
	var tiled=Capture("pixel-tile");
	if(untiled.r<.8f || tiled.g<.8f || tiled.r>.2f) throw new Exception($"Atlas tiling failed: {untiled} -> {tiled}");
	var layoutPixels=Enumerable.Range(0,64*64).Select(i=>(Color32)(i%64<16 ? Color.Red : i%64<32 ? Color.Blue : Color.Green)).ToArray();
	var layout=Texture.Create(64,64).WithData(layoutPixels).Finish(); owned.Add(layout);
	material.Set("g_tDiffuse",layout);
	for(int i=0;i<vertices.Length;i++) vertices[i].TexCoord0=new Vector2(.18f,.18f);
	mesh.SetVertexBufferData<Vertex>(vertices.AsSpan());
	var standard=Capture("standard-layout");
	material.Set("g_vPixelTileCells",new Vector2(1,4));
	var ptsC=Capture("pts-c");
	material.Set("g_vPixelTileCells",new Vector2(2,1));
	var ptsB=Capture("pts-b");
	if(standard.r<.8f || ptsC.g<.8f || ptsB.b<.8f) throw new Exception($"Specialized atlas layout failed: {standard}/{ptsB}/{ptsC}");
	var mount=await Sandbox.Mounting.Directory.Mount("payday");
	var hash=mount.GetType().Assembly.GetType("Diesel.IdString").GetMethod("Hash");
	int loaded=0;
	foreach(var item in new[]{
		("units/world/architecture/diamondheist/diamondheist","roof_blend"),
		("units/world/architecture/bank/bank_plaza/bank_plaza","ground_blend"),
		("units/world/architecture/street/facade","facade_tile"),
		("units/world/architecture/slaughterhouse/slaughterhouse_interior","tile_brick"),
		("units/world/architecture/slaughterhouse/slaughterhouse_alley","ground_blend")})
	{
		ulong slot=(ulong)hash.Invoke(null,new object[]{item.Item2});
		var path=$"mount://payday/{item.Item1}.material_config/{slot:x16}.vmat";
		var original=await ResourceLibrary.LoadAsync<Material>(path);
		if(original is null || original.IsError) throw new Exception($"Missing original layered material {path}");
		// Use a copy so fixture rendering never mutates cached map/browser materials.
		var preview=original.CreateCopy();
		preview.Set("g_flBackdrop",1f);
		for(int i=0;i<vertices.Length;i++) vertices[i].TexCoord0=new Vector2(i==1 || i==2 ? 1:0,i>=2?1:0);
		mesh.SetVertexBufferData<Vertex>(vertices.AsSpan());
		var renderer=scene.GetAllComponents<ModelRenderer>().Single();
		renderer.MaterialOverride=preview;
		Capture($"original-{loaded++}");
	}
	return new {Result="PASS: GPU masks, tint, three atlas layouts and original material loading/rendering",OriginalMaterials=loaded,separate,tint,alpha,separateTint,untiled,tiled};
}
finally { scene.Destroy(); foreach(var texture in owned) texture.Dispose(); }
