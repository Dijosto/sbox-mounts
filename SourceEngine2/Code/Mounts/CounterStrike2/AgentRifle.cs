using Sandbox;

namespace CounterStrike2;

static class AgentRifle
{
	internal static void Attach( SkinnedModelRenderer holder )
	{
		var model = Model.Load( "mount://cs2/weapons/models/m4a4/weapon_rif_m4a4.vmdl" );
		if ( model is null || model.IsError ) return;

		holder.CreateAttachments = true;
		var socket = holder.GetAttachmentObject( "weapon" );
		var root = model.Bones.GetBone( "weapon" );
		if ( !socket.IsValid() || root is null ) return;

		// The model's weapon joint is offset from its mesh origin.
		var rifle = new GameObject( socket, false, "M4A4" )
		{
			NetworkMode = NetworkMode.Never,
			LocalTransform = model.GetBoneTransform( root.Index ).ToLocal( Transform.Zero )
		};
		rifle.AddComponent<ModelRenderer>().Model = model;
		rifle.Enabled = true;
	}
}
