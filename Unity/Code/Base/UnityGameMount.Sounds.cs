using Sandbox;
using Sandbox.Mounting;
using Unity.Formats;

namespace Unity.Base;

public abstract partial class UnityGameMount
{
	/// <summary>
	/// An audio clip. Unity keeps each in an FMOD sound bank of its own.
	/// </summary>
	sealed class SoundLoader( UnityAsset asset ) : ResourceLoader<UnityGameMount>
	{
		protected override object Load()
		{
			var resource = asset.Read().Struct( "m_Resource" );
			var bank = Host.content.ReadResource( resource.String( "m_Source" ), resource.Long( "m_Offset" ), (int)resource.Long( "m_Size" ) );
			var sample = FmodSample.Read( bank );
			var options = new SoundFile.LoadOptions { Loop = sample.LoopStart >= 0, LoopStart = sample.LoopStart, LoopEnd = sample.LoopEnd };
			return SoundFile.FromOgg( Path, OggVorbis.Write( sample ), options );
		}
	}
}
