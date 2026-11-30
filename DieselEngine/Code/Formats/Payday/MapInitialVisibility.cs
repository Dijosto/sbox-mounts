namespace Diesel;

/// <summary>Initial placement visibility, without running heist events or future mission branches.</summary>
sealed class MapInitialVisibility
{
	readonly BundleDatabase database;
	readonly Dictionary<int, List<string>> sequences = [];
	readonly Dictionary<(string Unit, string States), bool> hidden = [];

	public MapInitialVisibility( BundleDatabase database, MissionData mission )
	{
		this.database = database;
		var active = mission.Scripts.Where( s => s.ActivateOnParsed ).Select( s => s.Name ).ToHashSet();
		var visited = new HashSet<int>();
		void Visit( MissionData.Element element )
		{
			if ( !element.Enabled || element.BaseDelay != 0 || !active.Contains( element.Script ) || !visited.Add( element.Id ) ) return;
			// Only unconditional links and immediate sequence calls are interpreted.
			// Timers, filters, random branches and script activation need game logic.
			if ( element.Class is not ("MissionScriptElement" or "ElementUnitSequence") ) return;
			if ( element.Class == "ElementUnitSequence" )
				foreach ( var entry in element.Values.Table( "trigger_list" )?.Children ?? [] )
				{
					if ( entry.GetValueOrDefault( "time" ) is not (float and 0f)
						|| entry.GetValueOrDefault( "notify_unit_id" ) is not float id
						|| entry.Text( "notify_unit_sequence" ) is not { Length: > 0 } sequence ) continue;
					if ( !sequences.TryGetValue( (int)id, out var list ) ) sequences[(int)id] = list = [];
					list.Add( sequence );
				}
			foreach ( var link in element.OnExecuted )
				if ( link.Delay == 0 && mission.Elements.TryGetValue( link.Id, out var next ) ) Visit( next );
		}
		foreach ( var script in mission.Scripts.Where( s => s.ActivateOnParsed ) )
			foreach ( var element in script.Elements.Where( e => e.ExecuteOnStartup ) ) Visit( element );
	}

	public bool IsHidden( ScriptTable placement )
	{
		string unit = placement.Text( "name" );
		var states = new List<string> { placement.Text( "mesh_variation" ) is { Length: > 0 } variation ? variation : "default" };
		if ( sequences.TryGetValue( (int)placement.Number( "unit_id" ), out var initial ) ) states.AddRange( initial );
		var key = (unit, string.Join( "\n", states ));
		if ( hidden.TryGetValue( key, out bool cached ) ) return cached;
		return hidden[key] = ReadHidden();

		bool ReadHidden()
		{
			if ( database.Find( "unit", unit ) is not { } unitBytes ) return false;
			var definition = XmlNode.Parse( System.Text.Encoding.UTF8.GetString( unitBytes ) );
			string path = definition.Element( "object" )?.Attribute( "file" );
			if ( path is null || database.Find( "object", path ) is not { } bytes ) return false;
			var obj = XmlNode.Parse( System.Text.Encoding.UTF8.GetString( bytes ) );
			if ( obj.Element( "sequence_manager" )?.Attribute( "file" ) is not { } sequencePath
				|| database.Find( "sequence_manager", sequencePath ) is not { } sequenceBytes ) return false;
			var manager = ScriptData.Read( sequenceBytes );
			var visibility = new SequenceVisibility();
			var graphics = UnitGeometry.GraphicsObjects( obj ).Select( g => g.Attribute( "name" ) ).ToHashSet();
			var bodies = (obj.Element( "bodies" )?.Elements( "body" ) ?? []).Select( b => b.Attribute( "name" ) ).ToHashSet();
			foreach ( var state in states )
			{
				var change = SequenceVisibility.Read( manager, state, lenient: true, immediateOnly: true );
				if ( change is null ) continue;
				// Shared sequence files also name meshes belonging to other variants.
				foreach ( var (name, enabled) in change.Objects ) if ( graphics.Contains( name ) ) visibility.Objects[name] = enabled;
				foreach ( var (name, enabled) in change.Bodies ) if ( bodies.Contains( name ) ) visibility.Bodies[name] = enabled;
			}
			if ( visibility.Objects.Count + visibility.Bodies.Count == 0 ) return false;
			var geometry = UnitGeometry.Read( definition, obj, visibility );
			// Only omit completely absent units. Partial geometry states still use
			// the normal importer, including its consistency checks.
			return geometry.Graphics.Count == 0 && geometry.Collision.Count == 0;
		}
	}
}
