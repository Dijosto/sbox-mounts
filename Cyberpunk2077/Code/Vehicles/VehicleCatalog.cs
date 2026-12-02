namespace Cyberpunk2077;

/// <summary>
/// A vehicle the mount provides: its id in mount paths, its entity template and the appearance it's built in (null for
/// the template's first).
/// </summary>
internal sealed record VehicleDefinition( string Id, string Title, string Entity, string Appearance = null )
{
	public string ModelPath => $"vehicles/{Id}/model";
	public string PrefabPath => $"vehicles/{Id}";
}

/// <summary>
/// The cars the mount provides, registered as models and as drivable prefabs the sandbox lists with its entities (its
/// mounted "item" prefabs). Each
/// is the sandbox's buggy (<see cref="VehicleFitter"/>) with the car's body.
/// </summary>
internal static class VehicleCatalog
{
	// A property rather than a field: hotloading keeps static fields' old values, so cars added since wouldn't register
	public static IReadOnlyList<VehicleDefinition> All =>
	[
		new( "archer_hella", "Archer Hella", @"base\vehicles\standard\v_standard2_archer_hella__basic_01.ent", "player_01" ),
		new( "thorton_galena", "Thorton Galena", @"base\vehicles\standard\v_standard2_thorton_galena_01__basic_01.ent" ),
		new( "villefort_cortes", "Villefort Cortes", @"base\vehicles\standard\v_standard2_villefort_cortes_01__basic_01.ent" ),
		new( "chevalier_thrax", "Chevalier Thrax", @"base\vehicles\standard\v_standard2_chevalier_thrax__basic_01.ent", "player_01" ),
		new( "makigai_maimai", "Makigai MaiMai", @"base\vehicles\standard\v_standard2_makigai_maimai_01_basic_01.ent" ),
		new( "thorton_mackinaw", "Thorton Mackinaw", @"base\vehicles\standard\v_standard3_thorton_mackinaw_01__basic_01.ent" ),
		new( "quadra_type66", "Quadra Type-66", @"base\vehicles\sport\v_sport2_quadra_type66__basic_01.ent" ),
		new( "mizutani_shion", "Mizutani Shion", @"base\vehicles\sport\v_sport2_mizutani_shion__basic_01.ent" ),
		new( "rayfield_caliburn", "Rayfield Caliburn", @"base\vehicles\sport\v_sport1_rayfield_caliburn__basic_01.ent" ),
		new( "porsche_911", "Porsche 911 Turbo", @"base\vehicles\sport\v_sport2_porsche_911turbo__basic_01.ent" ),
	];

	static readonly Dictionary<string, VehicleLayout> Layouts = new( StringComparer.Ordinal );

	public static void Register( MountContext context )
	{
		foreach ( var vehicle in All )
		{
			context.Add( ResourceType.Model, vehicle.ModelPath, new VehicleModelLoader( vehicle ) );

			var prefab = new VehiclePrefabLoader( vehicle );
			prefab.Tags.Add( "item" );
			prefab.Tags.Add( "vehicle" );
			context.Add( ResourceType.PrefabFile, vehicle.PrefabPath, prefab );
		}
	}

	/// <summary>
	/// Builds the vehicle's model, and notes its layout for the prefab.
	/// </summary>
	public static Model Build( GameMount mount, VehicleDefinition vehicle, string name )
	{
		var (model, layout) = VehicleModelBuilder.Build( mount, name, vehicle.Entity, vehicle.Appearance );
		lock ( Layouts ) Layouts[vehicle.Id] = layout;
		return model;
	}

	/// <summary>
	/// The layout of the vehicle's model as last built.
	/// </summary>
	public static VehicleLayout Layout( VehicleDefinition vehicle )
	{
		lock ( Layouts ) return Layouts.GetValueOrDefault( vehicle.Id );
	}
}

internal sealed class VehicleModelLoader : ResourceLoader<GameMount>
{
	readonly VehicleDefinition _vehicle;

	public VehicleModelLoader( VehicleDefinition vehicle ) => _vehicle = vehicle;

	protected override object Load()
	{
		try
		{
			return VehicleCatalog.Build( Host, _vehicle, Path );
		}
		catch ( Exception e )
		{
			Log.Warning( e, $"Couldn't build {Path}" );
			return Model.Error;
		}
	}
}

/// <summary>
/// A drivable car: the sandbox's buggy, fitted to the car's model.
/// </summary>
internal sealed class VehiclePrefabLoader : ResourceLoader<GameMount>
{
	readonly VehicleDefinition _vehicle;
	PrefabFile _prefab;

	public VehiclePrefabLoader( VehicleDefinition vehicle ) => _vehicle = vehicle;

	protected override object Load()
	{
		var modelPath = WeaponDefinition.MountPath( _vehicle.ModelPath, "vmdl" );
		var model = Model.Load( modelPath );
		if ( model is null || model.IsError || VehicleCatalog.Layout( _vehicle ) is not { } layout )
		{
			Log.Warning( $"Couldn't build {Path}: its model didn't build" );
			return null;
		}

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", _vehicle.Title ).WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			if ( VehicleFitter.Create( _vehicle.Title, model, layout ) is null )
			{
				Log.Warning( $"Couldn't build {Path}: the sandbox's buggy ({VehicleFitter.BuggyPrefab}) couldn't be copied" );
				return null;
			}
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
