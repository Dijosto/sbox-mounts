namespace UnrealEngine4.Formats;

/// <summary>
/// A skeleton shared by meshes and the animations that move them: its bones as they rest.
/// An animation's tracks name bones by their place here.
/// </summary>
internal sealed class UnrealSkeleton
{
	public UnrealProperties Properties { get; }
	public UnrealSkeletalMesh.Bone[] Bones { get; }

	public UnrealSkeleton( UnrealExport export )
	{
		var reader = export.Open();
		Properties = UnrealProperties.Read( reader );
		if ( reader.ReadBool32() ) reader.Skip( 16 ); // Object GUID
		Bones = UnrealSkeletalMesh.ReadBones( reader );
	}
}
