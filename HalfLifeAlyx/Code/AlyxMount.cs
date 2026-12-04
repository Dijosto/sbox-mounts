using Sandbox.Mounting;

namespace HalfLifeAlyx;

public sealed class AlyxMount : Source2BaseMount
{
	public override string Ident => "hlalyx";
	public override string Title => "Half-Life: Alyx";
	public override long? SteamAppId => 546560;
	protected override string PackagePath => "game/hlvr/pak01_dir.vpk";
}
