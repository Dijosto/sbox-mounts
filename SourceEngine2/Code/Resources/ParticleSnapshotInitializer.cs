using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SourceEngine2;

[Hide]
public sealed class ParticleSnapshotInitializer : Component
{
	public enum Field { Position = 0, Radius = 3, Roll = 4, Color = 6, Yaw = 12, ScratchFloat = 18, Pitch = 20, Normal = 21 }
	public record struct Binding( Field Field, bool Local, bool Reverse );
	[Property] public Color ColorScale { get; set; } = Color.White;
	[Property] public int SnapshotControlPoint { get; set; }
	[Property] public string SnapshotPath { get; set; }
	[Property] public Binding[] Bindings { get; set; } = [];
	[Property] public ParticleFloat? ScratchFloat { get; set; }
	[Property] public float RadiusScale { get; set; } = 1;
	[RequireComponent] public ParticleEffect Effect { get; set; }
	CompiledParticleSnapshot snapshot;
	int cursor;
	bool restoreColor;

	internal const string ScratchFloatKey = "SourceEngine2.ScratchFloat";

	internal void ResetRows() => cursor = 0;

	internal static bool Read( Dictionary<string, object> op, int snapshotCP, out Binding binding )
	{
		binding = default;
		if ( op.Keys.Any( k => k is not ("_class" or "m_nAttributeToRead" or "m_nAttributeToWrite" or "m_nLocalSpaceCP"
			or "m_nControlPointNumber" or "m_bLocalSpaceAngles" or "m_bReverse") )
			|| Convert.ToInt32( op.GetValueOrDefault( "m_nControlPointNumber" ) ) != snapshotCP ) return false;
		int local = Convert.ToInt32( op.GetValueOrDefault( "m_nLocalSpaceCP" ) ?? 0 );
		var field = (Field)Convert.ToInt32( op.GetValueOrDefault( "m_nAttributeToWrite" ) );
		int read = Convert.ToInt32( op.GetValueOrDefault( "m_nAttributeToRead" ) ?? -1 );
		if ( local is not (0 or -1) || !Enum.IsDefined( field ) || read >= 0 && read != (int)field ) return false;
		binding = new( field, local == 0 && (field == Field.Position || op.GetValueOrDefault( "m_bLocalSpaceAngles" ) is true),
			op.GetValueOrDefault( "m_bReverse" ) is true );
		return true;
	}

	internal static CompiledParticleSnapshot Load( string path ) =>
		string.IsNullOrEmpty( path ) ? null : MountUtility.FindLoader( path )?.GetOrCreate().GetAwaiter().GetResult() as CompiledParticleSnapshot;

	protected override void OnEnabled()
	{
		cursor = 0;
		var path = GetComponent<ParticleSnapshotBurst>()?.SnapshotPath ?? SnapshotPath
			?? Components.GetInAncestorsOrSelf<ParticleControlPoints>()?.Find( SnapshotControlPoint )?.SnapshotPath;
		snapshot = Load( path );
		restoreColor = snapshot is not null && Effect.ApplyColor && Bindings.Any( binding => binding.Field == Field.Color )
			&& !snapshot.GetVectors( "color" ).IsEmpty;
		if ( restoreColor ) Effect.ApplyColor = false;
		if ( snapshot is { Count: > 0 } || ScratchFloat.HasValue ) Effect.OnParticleCreated += Initialize;
	}

	protected override void OnDisabled()
	{
		Effect.OnParticleCreated -= Initialize;
		if ( restoreColor ) Effect.ApplyColor = true;
		snapshot = null;
	}

	void Initialize( Particle p )
	{
		if ( ScratchFloat is { } scratch ) p.Set( ScratchFloatKey, scratch.Evaluate( p, 1931 ) );
		if ( snapshot is not { Count: > 0 } ) return;
		foreach ( var binding in Bindings )
		{
			int row = binding.Reverse ? snapshot.Count - cursor - 1 : cursor;
			if ( binding.Field == Field.Normal )
			{
				var values = snapshot.GetVectors( "normal" );
				if ( !values.IsEmpty ) p.Set( "SourceEngine2.Normal", values[row] );
				continue;
			}
			if ( binding.Field == Field.ScratchFloat )
			{
				var values = snapshot.GetScalars( "scratch_float" );
				p.Set( ScratchFloatKey, values.IsEmpty ? 0f : values[row] );
				continue;
			}
			if ( binding.Field == Field.Color )
			{
				var colors = snapshot.GetVectors( "color" );
				if ( !colors.IsEmpty )
				{
					var rgb = colors[row] * Effect.Brightness.Evaluate( p, 4626 );
					p.Color = new Color( rgb.x, rgb.y, rgb.z ) * ColorScale;
				}
				continue;
			}
			if ( binding.Field == Field.Position )
			{
				var positions = snapshot.GetVectors( "position" );
				if ( !positions.IsEmpty )
					p.StartPosition = p.Position = binding.Local ? WorldPosition + WorldRotation * positions[row] : positions[row];
				continue;
			}
			var column = snapshot.GetScalars( binding.Field switch { Field.Radius => "radius", Field.Roll => "rotation", Field.Yaw => "yaw", _ => "pitch" } );
			if ( binding.Field == Field.Radius )
			{
				p.StartScale = (column.IsEmpty ? p.StartScale : column[row] * 2) * RadiusScale;
				p.Size = p.StartScale;
				continue;
			}
			if ( column.IsEmpty ) continue;
			var degrees = column[row].RadianToDegree();
			var axis = binding.Field switch { Field.Pitch => new Angles( degrees, 0, 0 ), Field.Yaw => new Angles( 0, degrees, 0 ), _ => new Angles( 0, 0, degrees ) };
			if ( binding.Local ) axis = (WorldRotation * axis.ToRotation()).Angles();
			switch ( binding.Field )
			{
				case Field.Pitch: p.StartAngles.pitch = axis.pitch; break;
				case Field.Yaw: p.StartAngles.yaw = axis.yaw; break;
				case Field.Roll: p.StartAngles.roll = axis.roll; break;
			}
			p.Angles = p.StartAngles;
		}
		if ( ++cursor == snapshot.Count ) cursor = 0;
	}
}
