using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	sealed class Sample( string file, UnrealPackage package, UnrealPackage.Export export, bool loop = false ) : ResourceLoader<GameMount>
	{
		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			type = ResourceType.Sound;
			return !loop && name.Equals( "loop.vsnd", System.StringComparison.OrdinalIgnoreCase ) ? new Sample( file, package, export, true ) : null;
		}

		protected override object Load()
		{
			using var stream = Host.files.OpenRead( file );
			return SoundFile.FromWav( Path, UnrealSound.Read( stream, package, export ), new SoundFile.LoadOptions { Loop = loop } );
		}
	}

	sealed class Music( string file ) : ResourceLoader<GameMount>
	{
		protected override object Load() => SoundFile.FromOgg( Path, Host.files.ReadAllBytes( file ) );
	}
}
