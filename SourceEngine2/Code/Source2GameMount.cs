using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace SourceEngine2;

public abstract class Source2GameMount : Source2BaseMount
{
	static readonly string[] PrefabExtensions = [".vpcf_c"];

	protected override IReadOnlyList<string> CompiledPrefabExtensions => PrefabExtensions;

	protected override PrefabFile CreateCompiledPrefab( string path, Dictionary<string, object> data )
		=> ParticlePrefab.Create( Ident, path, data );
}
