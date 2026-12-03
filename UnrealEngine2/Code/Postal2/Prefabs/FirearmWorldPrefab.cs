using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FirearmWorldPrefab( string model, string[] skins, Transform placement, bool skinned,
	string flashModel, Transform muzzle, float scale, Vector3 scale3D, bool useBulletTracer ) : Base.WorldModelPrefab( model, skins, placement, skinned )
{
	internal string CatModel, CatGraph, CatSkin;
	internal Transform CatPlacement;

	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		var world = root.AddComponent<FirearmWorld>();
		world.MuzzleEffect = null;
		world.TracerEffect = useBulletTracer ? GameObject.GetPrefab( $"mount://{Host.Ident}/{BulletTracerPrefab.AssetPath}" ) : null;
		world.Renderer = renderer as SkinnedModelRenderer;
		// Both the weapon mesh and the muzzle offset are relative to the holder's weapon bone.
		world.MuzzleGameObject = new GameObject( root, true, "Muzzle" ) { LocalTransform = muzzle };
		world.Flash = new GameObject( world.MuzzleGameObject, false, "Muzzle flash" );
		world.Flash.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://{Host.Ident}/models/{flashModel}.vmdl" );
		if ( CatModel is not null )
		{
			var cat = new GameObject( root, false, "Cat silencer" ) { LocalTransform = CatPlacement };
			world.Cat = cat.AddComponent<SkinnedModelRenderer>();
			world.Cat.Model = Model.Load( $"mount://{Host.Ident}/{CatModel}" );
			world.Cat.UseAnimGraph = true;
			world.Cat.Animation.Graph = Sandbox.Animation.Graph.Load( $"mount://{Host.Ident}/{CatGraph}" );
			world.Cat.Materials.SetOverride( 0, Material.Load( $"mount://{Host.Ident}/materials/{CatSkin}.vmat" ) );
		}
		world.DrawScale = scale;
		world.DrawScale3D = scale3D;
	}
}
