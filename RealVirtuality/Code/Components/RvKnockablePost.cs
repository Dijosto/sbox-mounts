namespace RealVirtuality;

/// <summary>
/// A lamp post that stands as a sleeping rigid body until something knocks it over.
/// </summary>
public sealed class RvKnockablePost : RvStreamedProp
{
	internal const string Tag = "rv_knockable";

	ModelRenderer renderer;
	ModelCollider collider;
	Rigidbody body;

	protected override void OnEnabled()
	{
		GameObject.Tags.Add( Tag );
	}

	internal override void SetResident( bool visible, bool solid )
	{
		if ( visible && !renderer.IsValid() )
		{
			renderer = GameObject.AddComponent<ModelRenderer>( false );
			renderer.Model = Model.Load( StreamModel );
		}
		if ( renderer.IsValid() )
			renderer.Enabled = visible;
		bool created = false;
		if ( solid && !body.IsValid() )
		{
			GameObject.Tags.Add( Tag );
			collider = GameObject.AddComponent<ModelCollider>( false );
			collider.Model = renderer.IsValid() ? renderer.Model : Model.Load( StreamModel );
			body = GameObject.AddComponent<Rigidbody>( false );
			body.StartAsleep = true;
			if ( collider.Model?.Physics?.Parts is { Count: 1 } parts && parts[0].Mass > 0 )
				body.MassOverride = parts[0].Mass;
			created = true;
		}
		if ( !body.IsValid() || body.Enabled == solid )
			return;
		if ( solid )
		{
			body.Enabled = true;
			collider.Enabled = true;
			if ( created )
				body.Sleeping = true;
		}
		else
		{
			collider.Enabled = false;
			body.Enabled = false;
		}
	}
}
