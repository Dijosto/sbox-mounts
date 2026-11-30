namespace RealVirtuality;

/// <summary>
/// A bird or insect that circles the player.
/// </summary>
internal sealed record FlyingAnimal( string Model, float Height, float Speed, string MoveSet, string Call, string FlightSound );

/// <summary>
/// How a placed building takes damage and collapses.
/// </summary>
internal sealed record BuildingDefinition( float Health )
{
	/// <summary>
	/// The model left behind once the building is destroyed.
	/// </summary>
	public string Ruin { get; init; }

	/// <summary>
	/// The animation the building's fragments play as it comes down.
	/// </summary>
	public string CollapseMotion { get; init; }

	/// <summary>
	/// Extra dust cloudlets, on top of the shared house smoke.
	/// </summary>
	public string[] DustTypes { get; init; } = [];

	/// <summary>
	/// Material swaps once the building is half destroyed.
	/// </summary>
	public RvDamageMaterials FacadeDamage { get; init; }

	/// <summary>
	/// Material swaps for the collapsing shell.
	/// </summary>
	public RvDamageMaterials DestroyedFacade { get; init; }
}

/// <summary>
/// What the addon configs say about the mounted content, resolved into the form the loaders
/// and components use. Rebuilt every time the game is mounted.
/// </summary>
internal sealed class GameDefinitions
{
	public CharacterMoves Moves { get; } = new();
	public CharacterFaces Faces { get; } = new();
	public WorldClasses Worlds { get; } = new();
	public List<EnvSoundLayer> EnvSounds { get; set; } = [];

	public HashSet<string> AnimalModels { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, FlyingAnimal> FlyingAnimals { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, DrivableVehicle> DrivableVehicles { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Memory points the model loader has to keep as attachments.
	/// </summary>
	public HashSet<string> DestructionSockets { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Buildings by model path.
	/// </summary>
	public Dictionary<string, BuildingDefinition> Buildings { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Vehicle and prop health by the path the model is registered under.
	/// </summary>
	public Dictionary<string, float> PropHealth { get; } = new( StringComparer.OrdinalIgnoreCase );

	public BuildingDefinition Building( string model ) => Buildings.GetValueOrDefault( model );

	/// <summary>
	/// The health of a registered model, which may be a variant of <paramref name="modelPath"/>.
	/// </summary>
	public float Health( string registeredPath, string modelPath )
	{
		if ( PropHealth.TryGetValue( registeredPath, out var health ) || PropHealth.TryGetValue( modelPath, out health ) )
			return health;

		return Building( modelPath )?.Health ?? 0;
	}

	public bool HasBuildingShell( string model ) =>
		Building( model ) is { } building && (building.Ruin is not null || building.CollapseMotion is not null || building.DestroyedFacade is not null);
}
