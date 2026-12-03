using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2;

internal sealed class Ammo( string title, int capacity ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = capacity };
}
