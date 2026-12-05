using Unity.Base;

namespace Unity.BloonsTD6;

/// <summary>
/// Bloons TD 6
/// </summary>
public sealed class BloonsTD6Mount : UnityGameMount
{
	public override string Ident => "btd6";
	public override string Title => "Bloons TD 6";
	public override long? SteamAppId => 960090;

	// The game also ships a half-resolution copy of every bundle, in a folder beside this one.
	protected override string BundleFolder => "BloonsTD6_Data/StreamingAssets/aa/StandaloneWindows64/Full";

	// A monkey stands about seventeen units tall.
	protected override float UnitsToInches => 4f;
}
