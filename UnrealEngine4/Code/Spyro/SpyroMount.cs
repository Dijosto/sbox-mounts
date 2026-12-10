using UnrealEngine4.Base;

namespace UnrealEngine4.Spyro;

/// <summary>
/// Spyro Reignited Trilogy
/// </summary>
public sealed partial class SpyroMount : UnrealGameMount
{
	public override string Ident => "spyro";
	public override string Title => "Spyro Reignited Trilogy";
	public override long? SteamAppId => 996580;

	protected override string ProjectName => "Falcon";
}
