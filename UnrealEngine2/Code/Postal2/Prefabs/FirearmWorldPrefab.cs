using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FirearmWorldPrefab( string model, string[] skins, Transform placement, bool skinned,
	string flashModel, Transform muzzle, float scale, Vector3 scale3D, bool useBulletTracer ) : Base.WorldModelPrefab( model, skins, placement, skinned )
{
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
		world.DrawScale = scale;
		world.DrawScale3D = scale3D;
	}
}
