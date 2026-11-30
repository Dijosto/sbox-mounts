using System.Globalization;
using System.Text;

namespace Diesel;

/// <summary>Reusable door motion discovered from literal sequence actions and authored animation groups.</summary>
sealed record ArticulatedDoorDefinition( ArticulatedDoorDefinition.Part[] Parts, string[] Omit, SequenceVisibility Visibility )
{
	public sealed record Part( string Root, float Closed, float Open, bool StartsOpen, int Group );

	public static ArticulatedDoorDefinition Find( BundleDatabase database, string unit, string state )
	{
		var definition = XmlNode.Parse( Encoding.UTF8.GetString( database.Find( "unit", unit ) ) );
		string path = definition.Element( "object" )?.Attribute( "file" );
		if ( path is null || database.Find( "object", path ) is not { } objectBytes ) return null;
		var obj = XmlNode.Parse( Encoding.UTF8.GetString( objectBytes ) );
		if ( obj.Element( "animations" ) is null
			|| obj.Element( "sequence_manager" )?.Attribute( "file" ) is not { } sequencePath
			|| database.Find( "sequence_manager", sequencePath ) is not { } sequenceBytes ) return null;
		var manager = ScriptData.Read( sequenceBytes );
		if ( !Sequences( manager ).Any( s => IsOpen( SequenceVisibility.Literal( s.Text( "name" ) ) ) ) ) return null;
		return Read( obj, manager, new ModelFile( database.Find( "model", path ) ), state );
	}

	static IEnumerable<ScriptTable> Sequences( ScriptTable manager ) =>
		manager.Table( "unit" ) is { } unit ? SequenceVisibility.Ordered( unit ).Where( s => s.Meta == "sequence" ) : [];

	// These are sequence semantics, not asset identities. A name alone never
	// creates motion: a literal animation action and moving controller are required.
	static bool IsOpen( string name ) => name?.Split( '_' ).Contains( "open" ) == true || name is "wide" or "ajar";
	static bool IsClose( string name ) => name?.Split( '_' ).Any( p => p is "close" or "closed" ) == true;

	public static ArticulatedDoorDefinition Read( XmlNode obj, ScriptTable manager, ModelFile model, string state )
	{
		var sequences = Sequences( manager ).ToArray();
		var groups = obj.Element( "animations" )?.Elements( "animation_group" ).ToArray() ?? [];
		if ( groups.Length == 0 ) return null;
		var nodes = model.RigNodes.ToDictionary( n => n.Id );
		var graphics = UnitGeometry.GraphicsObjects( obj ).Select( n => IdString.Hash( n.Attribute( "name" ) ) ).ToHashSet();
		var visible = UnitGeometry.GraphicsObjects( obj ).Where( n => n.Attribute( "enabled" )?.Trim() == "true" )
			.Select( n => IdString.Hash( n.Attribute( "name" ) ) ).ToHashSet();
		var parts = new List<Part>();
		var used = new HashSet<ulong>();
		var omit = new HashSet<string>();
		var selected = sequences.FirstOrDefault( s => SequenceVisibility.Literal( s.Text( "name" ) ) == state );
		var initial = selected ?? sequences.FirstOrDefault( s => s.Flag( "startup" ) )
			?? sequences.FirstOrDefault( s => SequenceVisibility.Literal( s.Text( "name" ) ) == "default" );
		var initialActions = Actions( initial, sequences );
		var defaults = Actions( sequences.FirstOrDefault( s => SequenceVisibility.Literal( s.Text( "name" ) ) == "default" ), sequences );
		var visibility = initial is null ? null : SequenceVisibility.Read( manager, SequenceVisibility.Literal( initial.Text( "name" ) ), lenient: true );
		if ( visibility is not null )
		{
			// Sequence files may be shared by object variants; unknown aliases must
			// not invalidate all of the real visibility changes in UnitGeometry.
			var bodies = (obj.Element( "bodies" )?.Elements( "body" ) ?? []).Select( b => b.Attribute( "name" ) ).ToHashSet();
			foreach ( var name in visibility.Objects.Keys.Where( n => !graphics.Contains( IdString.Hash( n ) ) ).ToArray() ) visibility.Objects.Remove( name );
			foreach ( var name in visibility.Bodies.Keys.Where( n => !bodies.Contains( n ) ).ToArray() ) visibility.Bodies.Remove( name );
			foreach ( var (name, enabled) in visibility.Objects )
			{
				ulong hash = IdString.Hash( name );
				if ( enabled && graphics.Contains( hash ) ) visible.Add( hash );
				else if ( !enabled ) visible.Remove( hash );
			}
		}
		// Prefer the placed direction/endpoint (open_out, ajar, etc.). Other
		// disjoint groups, such as the opposite end of a container, remain independent.
		string preferred = IsClose( state ) ? state.Replace( "closed", "open" ).Replace( "close", "open" ) : state;
		var openings = sequences.Where( s => IsOpen( SequenceVisibility.Literal( s.Text( "name" ) ) ) )
			.OrderByDescending( s => SequenceVisibility.Literal( s.Text( "name" ) ) == preferred );
		foreach ( var opening in openings )
		{
			int groupIndex = parts.Count;
			var actions = Actions( opening, sequences );
			foreach ( var action in actions.Where( a => a.Meta == "animation_group" && Enabled( a ) ) )
			{
				string groupName = SequenceVisibility.Literal( action.Text( "name" ) );
				var group = groups.FirstOrDefault( g => g.Attribute( "name" ) == groupName );
				if ( group is null ) continue;
				var names = group.Elements( "object" ).Where( n => n.Attribute( "enabled" ) != "false" )
					.Select( n => n.Attribute( "name" ) ).Where( n => n is not null ).ToArray();
				var tracks = model.ControllerTracks( names.Select( IdString.Hash ).ToHashSet(), includeDescendants: false );
				float duration = tracks.Values.SelectMany( t => t.PositionTimes.Concat( t.RotationTimes ) ).DefaultIfEmpty( 0 ).Max();
				int Depth( string name )
				{
					var node = nodes.Values.First( n => n.Name == IdString.Hash( name ) );
					int depth = 0;
					while ( node.Parent != 0 && depth <= nodes.Count ) { node = nodes[node.Parent]; depth++; }
					return depth;
				}
				foreach ( var name in names.Where( n => tracks.ContainsKey( IdString.Hash( n ) ) ).OrderBy( Depth ) )
				{
					var node = nodes.Values.First( n => n.Name == IdString.Hash( name ) );
					bool Descends( uint id )
					{
						for ( int depth = 0; id != 0 && depth <= nodes.Count; depth++ )
						{
							if ( id == node.Id ) return true;
							id = nodes[id].Parent;
						}
						return false;
					}
					var descendants = nodes.Values.Where( n => Descends( n.Id ) ).Select( n => n.Name ).ToHashSet();
					if ( !descendants.Overlaps( visible ) || descendants.Overlaps( used ) ) continue;
					if ( !Endpoint( action, duration, out float start, out float end ) ) continue;
					float closed = MathF.Abs( start - end ) < .0001f ? 0 : start;
					var defaultAction = defaults.LastOrDefault( a => a.Meta == "animation_group"
						&& SequenceVisibility.Literal( a.Text( "name" ) ) == groupName );
					if ( defaultAction is not null && Endpoint( defaultAction, duration, out _, out float defaultEnd ) ) closed = defaultEnd;
					var closing = sequences.Where( s => IsClose( SequenceVisibility.Literal( s.Text( "name" ) ) ) )
						.SelectMany( s => Actions( s, sequences ) )
						.FirstOrDefault( a => a.Meta == "animation_group" && (Enabled( a ) || a.ContainsKey( "time" ))
							&& SequenceVisibility.Literal( a.Text( "name" ) ) == groupName );
					if ( closing is not null && Endpoint( closing, duration, out _, out float closeEnd ) ) closed = closeEnd;
					if ( MathF.Abs( closed - end ) < .0001f ) continue;
					var initialAction = initialActions.LastOrDefault( a => a.Meta == "animation_group"
						&& SequenceVisibility.Literal( a.Text( "name" ) ) == groupName );
					bool startsOpen = initialAction is not null && Enabled( initialAction )
						&& Endpoint( initialAction, duration, out _, out float initialEnd ) && MathF.Abs( initialEnd - end ) < .0001f;
					parts.Add( new( name, closed, end, startsOpen, groupIndex ) );
					used.UnionWith( descendants );
				}
			}
			if ( parts.Count == groupIndex ) continue;
			// Source blocker bodies disabled by opening are replaced by the moving
			// leaves' own collision, rather than becoming permanent doorway walls.
			foreach ( var action in actions.Where( a => a.Meta == "body" && a.GetValueOrDefault( "enabled" ) is false ) )
				foreach ( var body in obj.Elements( "bodies" ).SelectMany( b => b.Elements( "body" ) )
					.Where( b => b.Attribute( "name" ) == SequenceVisibility.Literal( action.Text( "name" ) ) ) )
					foreach ( var child in body.Elements( "object" ).Where( o => o.Attribute( "collision_type" ) is not null ) )
						omit.Add( child.Attribute( "name" ) );
		}
		return parts.Count == 0 ? null : new( parts.ToArray(), omit.ToArray(), visibility );
	}

	static bool Enabled( ScriptTable action ) => action.GetValueOrDefault( "enabled" ) is not false
		&& action.Text( "enabled" ) is not "false";

	/// <summary>Separate authored breakable panes with matching exported graphics/collision nodes.</summary>
	public static HashSet<ulong> GlassObjects( XmlNode obj, UnitGeometry geometry, HashSet<ulong> selected )
	{
		var result = new HashSet<ulong>();
		foreach ( var decal in obj.Element( "decal_surfaces" )?.Elements( "decal_mesh" ) ?? [] )
		{
			string name = decal.Attribute( "name" );
			if ( decal.Attribute( "material" ) != "glass_breakable" || name?.StartsWith( "g_", StringComparison.Ordinal ) != true ) continue;
			// Diesel's paired export names identify the same pane. Require both
			// actual nodes and enabled geometry; never guess from the unit path.
			ulong graphic = IdString.Hash( name ), collision = IdString.Hash( "c_" + name[2..] );
			if ( selected.Contains( graphic ) && selected.Contains( collision )
				&& geometry.Graphics.Contains( graphic ) && geometry.Collision.Contains( collision ) )
			{
				result.Add( graphic );
				result.Add( collision );
			}
		}
		return result;
	}

	static List<ScriptTable> Actions( ScriptTable sequence, ScriptTable[] sequences )
	{
		var result = new List<ScriptTable>();
		var active = new HashSet<ScriptTable>();
		int budget = 4096;
		void Visit( ScriptTable current, int depth )
		{
			if ( current is null || depth > 32 || !active.Add( current ) ) return;
			foreach ( var action in SequenceVisibility.Ordered( current ) )
			{
				if ( --budget < 0 ) break;
				if ( action.ContainsKey( "condition" ) && action.GetValueOrDefault( "condition" ) is not true && action.Text( "condition" ) != "true" ) continue;
				if ( action.Meta == "run_sequence" )
				{
					string target = SequenceVisibility.Literal( action.Text( "name" ) );
					if ( target is not null ) Visit( sequences.FirstOrDefault( s => SequenceVisibility.Literal( s.Text( "name" ) ) == target ), depth + 1 );
				}
				else result.Add( action );
			}
			active.Remove( current );
		}
		Visit( sequence, 0 );
		return result;
	}

	static bool Endpoint( ScriptTable action, float duration, out float start, out float end )
	{
		start = end = 0;
		if ( !Enabled( action ) )
		{
			if ( !Number( action.GetValueOrDefault( "time" ), out start ) || start < 0 || start > 600 ) return false;
			end = start;
			return true;
		}
		if ( !Number( action.GetValueOrDefault( "speed" ) ?? 1f, out float speed ) ) return false;
		return Number( action.GetValueOrDefault( "from" ) ?? action.GetValueOrDefault( "time" ) ?? (speed < 0 ? duration : 0f), out start )
			&& Number( action.GetValueOrDefault( "to" ) ?? action.GetValueOrDefault( "end_time" ) ?? (speed < 0 ? 0f : duration), out end )
			// Sequences may run beyond the final key; Diesel holds that final pose.
			&& start >= 0 && end >= 0 && start <= 600 && end <= 600;
	}

	// Source timestamps commonly use frame/30 literals. Never evaluate Lua.
	static bool Number( object value, out float number )
	{
		number = 0;
		if ( value is float f ) { number = f; return float.IsFinite( f ); }
		if ( value is not string text ) return false;
		var terms = text.Split( '/' );
		if ( terms.Length > 2 || !float.TryParse( terms[0], NumberStyles.Float, CultureInfo.InvariantCulture, out number ) ) return false;
		if ( terms.Length == 2 )
		{
			if ( !float.TryParse( terms[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float divisor ) || divisor == 0 ) return false;
			number /= divisor;
		}
		return float.IsFinite( number );
	}
}
