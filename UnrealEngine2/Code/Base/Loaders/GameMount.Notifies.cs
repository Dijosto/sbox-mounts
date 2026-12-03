using Sandbox.Animation;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	// Several animation sets can import the same notify object from another package.
	sealed class NotifySource( string path, UnrealPackage package, UnrealPackage.Export export )
	{
		bool loaded;
		AnimationEvent payload;

		public AnimationEvent Load( GameMount host, Stream local )
		{
			if ( loaded ) return payload;
			using var external = local is null ? host.files.OpenRead( path ) : null;
			using var reader = new ExportReader( local ?? external, package, export );
			var sample = package.ClassName( export ) == "AnimNotify_Sound" ? new AnimationSound() : null;
			while ( reader.ReadTag( out var tag ) )
			{
				switch ( tag.Name )
				{
					case "EventName":
						var target = reader.ReadObjectName();
						if ( target != "None" ) payload = new AnimationTrigger { EventName = target };
						break;
					case "NotifyName":
						var name = reader.ReadObjectName();
						if ( name != "None" ) payload = new AnimationNotify { Name = name };
						break;
					case "Sound" when sample is not null:
						int id = reader.ReadIndex();
						if ( id != 0 ) sample.Sample = $"mount://{host.Ident}/sounds/{package.ObjectPath( id, Path.GetFileNameWithoutExtension( path ) )}.vsnd";
						break;
					case "Volume" when sample is not null: sample.Volume = reader.ReadSingle(); break;
					case "Radius" when sample is not null: sample.Radius = reader.ReadInt32() * host.UnitsToInches; break;
				}
				reader.BaseStream.Position = tag.End;
			}
			if ( sample?.Sample is not null ) payload = sample;
			loaded = true;
			return payload;
		}
	}
}
