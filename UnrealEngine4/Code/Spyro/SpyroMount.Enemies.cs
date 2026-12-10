using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs.Layers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnrealEngine4.Base;
using UnrealEngine4.Formats;
using Quaternion = System.Numerics.Quaternion;

namespace UnrealEngine4.Spyro;

public sealed partial class SpyroMount
{
	// A hit from an enemy costs Spyro one of the four he can take.
	const float HitDamage = 25;

	/// <summary>
	/// Lists an NPC for every character blueprint that runs on the game's enemy states.
	/// </summary>
	internal override void AddGame( MountContext context, List<string> blueprints )
	{
		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( string blueprint in blueprints.OrderBy( b => b, StringComparer.OrdinalIgnoreCase ) )
		{
			// A character's blueprint is named for its number in the cast: BP_CES1009_Goon.
			string name = blueprint[(blueprint.LastIndexOf( '/' ) + 1)..];
			if ( !name.StartsWith( "BP_C" ) || name.Length < 12 || !char.IsDigit( name[6] ) || name[10] != '_' ) continue;
			UnrealPackage package;
			try
			{
				package = Content.Package( blueprint );
			}
			catch ( Exception )
			{
				continue;
			}
			if ( package is null || !package.Exports.Any( e => package.ClassName( e ) is "FalconEnemyComponent" or "FalconEnemyStateComponent" ) ) continue;

			string called = name[11..];
			string file = called.ToLowerInvariant();
			if ( !taken.Add( file ) ) taken.Add( file = name[3..].ToLowerInvariant() );
			var loader = new EnemyPrefab( blueprint, Spaced( called ) );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{file}.prefab", loader );
		}
		AddLoot( context, blueprints );
	}

	/// <summary>
	/// A name run together, with spaces between its words.
	/// </summary>
	static string Spaced( string name )
	{
		var spaced = new System.Text.StringBuilder();
		for ( int i = 0; i < name.Length; i++ )
		{
			char letter = name[i] == '_' ? ' ' : name[i];
			if ( i > 0 && char.IsUpper( letter ) && (char.IsLower( name[i - 1] ) || char.IsDigit( name[i - 1] )) ) spaced.Append( ' ' );
			spaced.Append( letter );
		}
		return spaced.ToString();
	}

	sealed class EnemyPrefab( string blueprint, string title ) : ResourceLoader<SpyroMount>
	{
		PrefabFile prefab;

		protected override Task<object> LoadAsync()
		{
			var parts = Host.ClassComponents( blueprint, out var defaults );
			if ( Host.EnemyMesh( parts ) is not { } mesh ) return Task.FromResult<object>( null );
			var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
				.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", Host.ResourceUri( mesh, "vmdl" ) );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var go = new GameObject( true, title );
				if ( Host.BuildEnemy( go, title, parts, defaults, 1, Host.ClassSockets( blueprint ) ) is null ) return Task.FromResult<object>( null );
			}
			return Task.FromResult<object>( prefab = builder.Create() );
		}

		protected override void Shutdown() => PrefabBuilder.Destroy( prefab );
	}

	string EnemyMesh( Dictionary<string, (string Class, UnrealProperties Properties)> parts )
	{
		if ( parts.TryGetValue( "CharacterMesh0", out var body ) && body.Properties.Object( "SkeletalMesh" ).Path is { } path ) return path;
		foreach ( var part in parts.Values )
			if ( part.Class == "SkeletalMeshComponent" && part.Properties.Object( "SkeletalMesh" ).Path is { } other ) return other;
		return null;
	}

	/// <summary>
	/// A whirlwind that lifts: its capsule is the column of air, as high as the actor is set to carry, and the way
	/// up takes as long as the timeline its blueprint runs it by.
	/// </summary>
	void PlaceWhirlwind( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( placed.Class != "CapsuleComponent" || placed.Name != "Capsule" || placed.Owner is not { } actor || !actor.Has( "TravelHeight" ) || actor.Has( "PartnerPortalRow" ) ) return;
		float half = placed.Properties.Float( "CapsuleHalfHeight", 44 ) * placed.Scale.z;
		var column = Stand( parent, placed );
		column.Name = $"{placed.OwnerName} column";
		column.IsStatic = false;
		column.WorldScale = 1;
		column.WorldPosition = ToEngine( placed.Position - new Vector3( 0, 0, half ) );
		var wind = column.AddComponent<Whirlwind>();
		wind.Height = actor.Float( "TravelHeight", 300 ) * placed.Scale.z * Scale;
		wind.Radius = placed.Properties.Float( "CapsuleRadius", 22 ) * MathF.Max( placed.Scale.x, placed.Scale.y ) * Scale;
		wind.Duration = WhirlwindRise;
	}

	// The length of the timeline a whirlwind's blueprint carries its rider up by, in seconds.
	const float WhirlwindRise = 1;

	/// <summary>
	/// A portal, or a whirlwind out of a level: the region the game takes its player away from leads to the level
	/// its row of the game's table names, and the mark it sets a returning player down at is somewhere to arrive.
	/// The rest of the actor is placed as any other.
	/// </summary>
	void PlacePortal( GameObject parent, UnrealLevel.Placed placed )
	{
		if ( placed.Owner is not { } actor || actor.Struct( "PartnerPortalRow" )?.String( "RowName" ) is not { } row || row == "None" ) return;
		if ( placed.Class == "ArrowComponent" && placed.Name is "ReturnLocator" or "FinalLocator" )
		{
			var mark = Stand( parent, placed );
			mark.Name = $"{placed.OwnerName} arrival";
			mark.IsStatic = false;
			mark.WorldScale = 1;
			mark.AddComponent<Arrival>().Place = placed.OwnerName;
			return;
		}
		if ( placed.Class != "BoxComponent" || placed.Name != "TrasitionTrigger" ) return;

		// The level whose name begins with the row's: the world that gathers its parts, which one level may itself be streamed in by another.
		string prefix = $"/{row}_";
		string world = Levels.Where( level => level.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
			.OrderByDescending( level => level.Contains( "MASTER", StringComparison.OrdinalIgnoreCase ) ).ThenBy( level => level.Length ).FirstOrDefault();
		if ( world is null ) return;

		var region = Stand( parent, placed );
		region.Name = $"{placed.OwnerName} way through";
		region.IsStatic = false;
		region.Tags.Add( "trigger" );
		var box = region.AddComponent<BoxCollider>();
		box.Scale = placed.Properties.Vector( "BoxExtent", new Vector3( 32, 32, 32 ) ) * 2 * Scale;
		box.IsTrigger = true;
		var portal = region.AddComponent<Portal>();
		portal.Level = $"mount://{Ident}/{world.TrimStart( '/' )}.scene";
		portal.Arrival = actor.String( "PartnerPortalName" );
	}

	/// <summary>
	/// An enemy placed in a world stands there as an NPC, made from what its own components were left as; the rest
	/// of what makes up its actor is that NPC's, and is placed no other way.
	/// </summary>
	internal override bool PlaceActor( GameObject parent, UnrealLevel.Placed placed )
	{
		// A level begins where its start stands: an actor of the game's own, rooted at a capsule as a player's start is.
		if ( placed.Class == "CapsuleComponent" && placed.OwnerName?.EndsWith( "_LevelStart", StringComparison.OrdinalIgnoreCase ) == true )
		{
			if ( placed.Owner?.Object( "RootComponent" ).Name is not { } root || root == placed.Name ) PlaceSpawn( parent, placed, false );
			return true;
		}
		if ( PlaceLoot( parent, placed ) || PlaceChest( parent, placed ) ) return true;
		PlacePortal( parent, placed );
		PlaceWhirlwind( parent, placed );
		if ( placed.Class == "FalconEnemyStateComponent" ) return true;
		var siblings = placed.Level.Siblings( placed );
		if ( !siblings.Exists( s => s.Class == "FalconEnemyComponent" ) ) return false;
		if ( placed.Class != "FalconEnemyComponent" ) return true;

		var parts = new Dictionary<string, (string Class, UnrealProperties Properties)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var sibling in siblings ) parts.TryAdd( sibling.Name, (sibling.Class, sibling.Properties) );
		var capsule = siblings.Find( s => s.Class == "CapsuleComponent" );
		if ( capsule is null || EnemyMesh( parts ) is null ) return true;

		string title = placed.OwnerClass is { Length: > 14 } type && type.StartsWith( "BP_C" ) ? Spaced( type[11..].Replace( "_C", "" ) ) : placed.OwnerClass ?? "Enemy";
		var rotation = capsule.Rotation;
		var go = new GameObject( true, title )
		{
			Parent = parent,
			WorldTransform = new Transform( ToEngine( capsule.Position ), ToEngine( new Vector4( rotation.X, rotation.Y, rotation.Z, rotation.W ) ) )
		};
		var enemy = BuildEnemy( go, title, parts, placed.Owner ?? new UnrealProperties(), capsule.Scale.z );
		if ( enemy is null )
		{
			go.Destroy();
			return true;
		}

		enemy.Drops = Holds( placed );

		// It stands on its feet, where its capsule's middle was.
		go.WorldPosition -= Vector3.Up * capsule.Properties.Float( "CapsuleHalfHeight", 88 ) * capsule.Scale.z * Scale;

		// The path it walks is the one laid nearest it.
		if ( enemy.States.Exists( s => s.Movement is >= EnemyMovement.Waypoints and <= EnemyMovement.WaypointsReversedLooped ) )
		{
			float nearest = float.MaxValue;
			foreach ( var path in placed.Level.Components )
			{
				if ( path.Class != "SplineComponent" || path.OwnerClass != "PhasmidPatrolPath" ) continue;
				var points = new List<Vector3>();
				foreach ( var item in path.Properties.Struct( "SplineCurves" )?.Struct( "Position" )?.Array( "Points" ) ?? [] )
					if ( item is UnrealProperties point ) points.Add( ToEngine( path.Position + (Vector3)System.Numerics.Vector3.Transform( point.Vector( "OutVal" ) * path.Scale, path.Rotation ) ) );
				if ( points.Count == 0 ) continue;
				float away = points.Min( p => p.Distance( go.WorldPosition ) );
				if ( away >= nearest ) continue;
				nearest = away;
				enemy.Waypoints = points;
			}
		}
		Game.ActiveScene.NavMesh.IsEnabled = true;
		return true;
	}

	/// <summary>
	/// Players start a level at its start. The other starts a hub has are where each of its portals lets a player
	/// back out, and are only somewhere to begin in a world with no start of its own.
	/// </summary>
	internal override void FinishLevel( GameObject root )
	{
		var spawns = root.GetComponentsInChildren<SpawnPoint>().ToList();
		if ( !spawns.Exists( s => s.GameObject.Name.EndsWith( "_LevelStart", StringComparison.OrdinalIgnoreCase ) ) ) return;
		foreach ( var spawn in spawns )
		{
			if ( !spawn.GameObject.Name.EndsWith( "_LevelStart", StringComparison.OrdinalIgnoreCase ) )
			{
				spawn.GameObject.Destroy();
				continue;
			}

			spawn.GameObject.GetOrAddComponent<LevelStart>();
		}
	}

	/// <summary>
	/// Makes an object an enemy: its body, its hull, what moves it, and the states that run it.
	/// </summary>
	Enemy BuildEnemy( GameObject go, string title, Dictionary<string, (string Class, UnrealProperties Properties)> parts, UnrealProperties defaults, float size, Dictionary<string, string> attached = null )
	{
		string meshPath = EnemyMesh( parts );
		var model = meshPath is null ? null : Model.Load( ResourceUri( meshPath, "vmdl" ) );
		if ( model is null || model.IsError ) return null;
		var body = parts.Values.First( p => p.Class == "SkeletalMeshComponent" && p.Properties.Object( "SkeletalMesh" ).Path == meshPath ).Properties;
		var capsule = parts.Values.FirstOrDefault( p => p.Class == "CapsuleComponent" ).Properties ?? new UnrealProperties();
		if ( size == 1 ) size = capsule.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) ).z;
		float half = capsule.Float( "CapsuleHalfHeight", 88 ) * size * Scale, radius = MathF.Min( capsule.Float( "CapsuleRadius", 34 ) * size * Scale, half );

		go.NetworkMode = NetworkMode.Object;
		go.Tags.Add( "npc" );

		// The body hangs from the capsule's middle, turned and sized as the blueprint has it.
		var bodyTurn = UnrealLevel.ToQuaternion( body.Get<UnrealRotator>( "RelativeRotation" ) );
		var bodyPlace = body.Vector( "RelativeLocation" );
		var bodySize = body.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) );
		Vector3 Local( Vector3 unreal ) => ToEngine( unreal * size ) + Vector3.Up * half;
		var visual = new GameObject( go, true, "Model" )
		{
			LocalPosition = Local( bodyPlace ),
			LocalRotation = ToEngine( new Vector4( bodyTurn.X, bodyTurn.Y, bodyTurn.Z, bodyTurn.W ) ),
			LocalScale = bodySize * size
		};
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		Reskin( renderer, body.Array( "OverrideMaterials" ), true );

		var hull = new GameObject( go, true, "Collider" );
		hull.Tags.Add( "playercontroller" );
		var shape = hull.AddComponent<CapsuleCollider>();
		shape.Radius = radius;
		shape.Start = Vector3.Up * radius;
		shape.End = Vector3.Up * MathF.Max( half * 2 - radius, radius );
		var rigid = go.AddComponent<Rigidbody>();
		rigid.MotionEnabled = false;
		rigid.EnableImpactDamage = false;
		rigid.CollisionEventsEnabled = true;
		rigid.Locking = new PhysicsLock { Pitch = true, Roll = true };

		var movement = parts.Values.FirstOrDefault( p => p.Class.EndsWith( "CharacterMovementComponent" ) ).Properties ?? new UnrealProperties();
		float speed = movement.Float( "MaxWalkSpeed", 600 ) * size * Scale;
		var agent = go.AddComponent<NavMeshAgent>();
		agent.Radius = radius;
		agent.Height = half * 2;
		agent.MaxSpeed = speed;
		agent.Acceleration = movement.Float( "MaxAcceleration", 2048 ) * size * Scale;
		var navigation = go.AddComponent<NavigationLayer>();
		// A body of its own on the ground: the routes laid over these hills run well under and over the ground itself.
		navigation.MovementMode = NavigationLayer.MovementModes.Physics;
		navigation.WalkSpeed = speed;
		navigation.RunSpeed = speed;
		go.AddComponent<SensesLayer>();
		var animation = go.AddComponent<AnimationLayer>();
		animation.EnableFootstepSounds = false;

		var enemy = go.AddComponent<Enemy>();
		enemy.DisplayName = title;
		enemy.Faction = "spyro_enemy";
		enemy.Renderer = renderer;
		enemy.Animation = animation;
		enemy.EyeHeight = half * 1.6f;
		enemy.Hull = hull;
		enemy.Speed = speed;
		enemy.TurnRate = movement.Get( "RotationRate", new UnrealRotator( 0, 360, 0 ) ).Yaw;

		var sequences = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < model.AnimationCount; i++ ) sequences[model.GetAnimationName( i )] = model.GetAnimationName( i );

		// With no animation of its own a state stands or runs: the two ends of the blueprint's blend between them.
		if ( Content.Find( defaults.Object( "LocomotionBlendspace" ).Path ?? "" ) is { } blend )
		{
			float least = float.MaxValue, most = float.MinValue;
			foreach ( var item in blend.Properties().Array( "SampleData" ) )
			{
				if ( item is not UnrealProperties sample || sample.Object( "Animation" ).Name is not { } name || !sequences.TryGetValue( name, out name ) ) continue;
				float at = sample.Vector( "SampleValue" ).x;
				if ( at < least ) (least, enemy.IdleSequence) = (at, name);
				if ( at > most ) (most, enemy.MoveSequence) = (at, name);
			}
		}
		enemy.IdleSequence ??= Plainest( sequences.Keys, "idle" );
		enemy.MoveSequence ??= Plainest( sequences.Keys, "run" ) ?? Plainest( sequences.Keys, "walk" ) ?? Plainest( sequences.Keys, "locomotion" ) ?? Plainest( sequences.Keys, "move" );

		var sockets = Sockets( meshPath );

		// What it holds: an actor of its own in the game, here its mesh on the bone whose socket it is hung from.
		foreach ( var (key, part) in parts )
		{
			if ( part.Class != "ChildActorComponent" || part.Properties.Object( "ChildActorClass" ).Path is not { } held || !held.Contains( '.' ) ) continue;
			string socketName = part.Properties.String( "AttachSocketName" ) ?? attached?.GetValueOrDefault( key );
			if ( socketName is null || socketName == "None" ) continue;
			var (bone, place, turn) = sockets.TryGetValue( socketName, out var socket ) ? socket : (socketName, default, default);

			var pieces = ClassComponents( held[..held.IndexOf( '.' )], out _ );
			foreach ( var piece in pieces.Values )
			{
				string path = piece.Class switch
				{
					"SkeletalMeshComponent" => piece.Properties.Object( "SkeletalMesh" ).Path,
					"StaticMeshComponent" => piece.Properties.Object( "StaticMesh" ).Path,
					_ => null
				};
				if ( path is null || !piece.Properties.Bool( "bVisible", true ) || piece.Properties.Bool( "bHiddenInGame" ) ) continue;
				var form = Model.Load( ResourceUri( path, "vmdl" ) );
				if ( form is null || form.IsError ) continue;

				// On the bone: the socket's place there, then the holder's own setting of it, then the piece's in its actor.
				var onBone = new Transform( ToEngine( place ), ToEngine( turn ) );
				var set = new Transform( ToEngine( part.Properties.Vector( "RelativeLocation" ) ), ToEngine( part.Properties.Get<UnrealRotator>( "RelativeRotation" ) ) );
				var own = new Transform( ToEngine( piece.Properties.Vector( "RelativeLocation" ) ), ToEngine( piece.Properties.Get<UnrealRotator>( "RelativeRotation" ) ) );
				var whole = onBone.ToWorld( set ).ToWorld( own );

				var thing = new GameObject( go, true, key );
				var drawn = thing.AddComponent<ModelRenderer>();
				drawn.Model = form;
				Reskin( drawn, piece.Properties.Array( "OverrideMaterials" ) );
				var hold = thing.AddComponent<Held>();
				hold.Body = renderer;
				hold.Bone = bone;
				hold.Place = whole.Position;
				hold.Turn = whole.Rotation;
				hold.Size = part.Properties.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) ) * piece.Properties.Vector( "RelativeScale3D", new Vector3( 1, 1, 1 ) );
			}
		}

		// A place beside the body, as the body's own animations give it, in the enemy's terms.
		Vector3 Beside( Vector3 unreal ) => Local( bodyPlace + (Vector3)System.Numerics.Vector3.Transform( unreal * bodySize, bodyTurn ) );

		foreach ( var (key, part) in parts )
		{
			if ( part.Class == "FalconEnemyComponent" )
			{
				enemy.InitialState = part.Properties.String( "InitalStateName" );
				enemy.GlobalTriggers = Triggers( part.Properties.Array( "GlobalTriggers" ) );
				// Left at its great default an enemy has no count of hits: the first that hurts it is its last.
				int hits = part.Properties.Int( "HitPoints", 1 );
				enemy.MaxHealth = enemy.Health = hits is < 1 or > 1000 ? 1 : hits;
			}
			if ( part.Class != "FalconEnemyStateComponent" || part.Properties.Struct( "State" ) is not { } read ) continue;

			// A state left unnamed goes by its component's name: "State: LaunchToDeath", "FalconEnemyState_Flee".
			string stateName = read.String( "StateName" );
			if ( stateName is null or "" or "None" )
			{
				stateName = key;
				foreach ( string lead in new[] { "State: ", "FalconEnemyState_", "State_" } )
					if ( stateName.StartsWith( lead, StringComparison.OrdinalIgnoreCase ) ) stateName = stateName[lead.Length..];
			}
			if ( enemy.States.Exists( s => s.Name.Equals( stateName, StringComparison.OrdinalIgnoreCase ) ) ) continue;

			var state = new EnemyState
			{
				Name = stateName,
				DisableCollision = read.Bool( "bDisableCollision" ),
				DestroyOnExit = read.Bool( "bDestroySelfOnExit" ),
				WanderRadius = read.Float( "WanderOuterRadius", 300 ) * Scale,
				WanderDelay = read.Float( "WanderDelay", 1 ),
				Triggers = Triggers( read.Array( "Triggers" ) ),
				Movement = (read.String( "MovementMode" ) ?? "").Split( "::" )[^1] switch
				{
					"FacePlayer" => EnemyMovement.FacePlayer,
					"SeekPlayer" => EnemyMovement.SeekPlayer,
					"FleeFromPlayer" => EnemyMovement.FleeFromPlayer,
					"TraverseWaypointsOnce" => EnemyMovement.Waypoints,
					"TraverseWaypointsLooped" => EnemyMovement.WaypointsLooped,
					"ReverseTraverseWaypoints" => EnemyMovement.WaypointsReversed,
					"ReverseTraverseWaypointsLooped" => EnemyMovement.WaypointsReversedLooped,
					"ReturnToOrigin" or "ReturnToOriginWithoutFacing" => EnemyMovement.ReturnToOrigin,
					"Wander" => EnemyMovement.Wander,
					"LaunchFromDamage" => EnemyMovement.Launched,
					_ => EnemyMovement.None
				}
			};

			// A blow flings an enemy as hard as the kind of blow says; the least of them is the plain hit.
			if ( state.Movement == EnemyMovement.Launched )
			{
				(state.LaunchSpeed, state.LaunchAngle) = (1000 * Scale, 50);
				float least = float.MaxValue;
				if ( read.Get( "DamageTypeLaunchParamsOverrides" ) is Dictionary<object, object> launches )
					foreach ( var value in launches.Values )
						if ( value is UnrealProperties launch && launch.Float( "Magnitude" ) is > 0 and var magnitude && magnitude < least )
							(least, state.LaunchSpeed, state.LaunchAngle) = (magnitude, magnitude * Scale, launch.Float( "AngleDegrees", 45 ));
			}
			if ( read.Struct( "ExitStateEmitter" )?.Object( "EmitterTemplate" ).Path is { } leaving ) state.ExitEffect = ResourceUri( leaving, "prefab" );

			var windows = new Dictionary<int, (float From, float Until)>();
			var fired = new List<(string Name, float Time)>();
			UnrealMontage montage = null;
			try
			{
				if ( Content.Find( read.Object( "Montage" ).Path ?? "" ) is { } found ) montage = UnrealMontage.Read( found );
			}
			catch ( Exception e )
			{
				Log.Warning( $"{title} {stateName}: {e.Message}" );
			}
			if ( montage is not null && montage.Segments.Count > 0 && sequences.TryGetValue( montage.Segments[0].Sequence, out string sequence ) )
			{
				state.Sequence = sequence;
				state.Rate = montage.Segments[0].Rate <= 0 ? 1 : montage.Segments[0].Rate;
				state.Length = montage.Length;
				state.Loops = montage.Loops;
				foreach ( var notify in montage.Notifies )
				{
					switch ( notify.Class )
					{
						case "AnimNotify_AkEvent_C":
							if ( SoundEventUri( notify.Properties.Object( "Event" ).Path ) is { } sound ) state.Cues.Add( new EnemyCue { Time = notify.Time, Sound = sound } );
							break;
						case "AnimNotify_PlayParticleEffect":
							if ( notify.Properties.Object( "PSTemplate" ).Path is { } effect )
							{
								var made = new EnemyCue { Time = notify.Time, Effect = ResourceUri( effect, "prefab" ), Offset = Beside( notify.Properties.Vector( "LocationOffset" ) ) };
								if ( notify.Properties.String( "SocketName" ) is { } hung && hung != "None" )
								{
									// Hung from a socket, it is the socket's bone it comes from, the socket's own place on the bone added.
									var (bone, place, _) = sockets.TryGetValue( hung, out var socket ) ? socket : (hung, default, default);
									made.Bone = bone;
									made.Offset = ToEngine( place + notify.Properties.Vector( "LocationOffset" ) );
								}
								state.Cues.Add( made );
							}
							break;
						case "AnimNotifyState_Trail":
							// The trail of a swing: stretched between two sockets for as long as the notify lasts.
							if ( notify.Properties.Object( "PSTemplate" ).Path is { } swung && notify.Properties.String( "FirstSocketName" ) is { } nearName && notify.Properties.String( "SecondSocketName" ) is { } farName )
							{
								var (nearBone, nearPlace, _) = sockets.TryGetValue( nearName, out var nearSocket ) ? nearSocket : (nearName, default, default);
								var (farBone, farPlace, _) = sockets.TryGetValue( farName, out var farSocket ) ? farSocket : (farName, default, default);
								state.Cues.Add( new EnemyCue { Time = notify.Time, Effect = ResourceUri( swung, "prefab" ), Bone = nearBone, Offset = ToEngine( nearPlace ), FarBone = farBone, FarOffset = ToEngine( farPlace ), Length = MathF.Max( notify.Duration, 0.05f ) } );
							}
							break;
						case "FalconNotify_SpawnProjectileFromStateMachine":
							// Named for the one of the state's projectiles it lets off: "Projectile: StompArc".
							fired.Add( (notify.Name[(notify.Name.IndexOf( ':' ) + 1)..].Trim(), notify.Time) );
							break;
						case "FalconNotifyState_SpawnCollisionRegionFromStateMachine":
							if ( int.TryParse( notify.Name[(notify.Name.LastIndexOf( ' ' ) + 1)..], out int region ) ) windows[region] = (notify.Time, notify.Time + notify.Duration);
							break;
					}
				}
			}

			// What the state lets off as it is entered.
			if ( read.Struct( "EnterStateEmitter" ) is { } entry && entry.Object( "EmitterTemplate" ).Path is { } burst )
				state.Cues.Insert( 0, new EnemyCue { Effect = ResourceUri( burst, "prefab" ), Offset = Local( entry.Vector( "Location" ) ) } );

			foreach ( var (called, time) in fired )
			{
				UnrealProperties settings = null;
				foreach ( var item in read.Array( "ProjectileSettings" ) )
					if ( settings is null && item is UnrealProperties one && string.Equals( one.String( "Name" ) ?? "None", called, StringComparison.OrdinalIgnoreCase ) ) settings = one;
				if ( settings is null ) continue;

				// It starts beside the body and heads the way the body's own terms turn it.
				var start = settings.Struct( "RelativeSpawnTransform" );
				var turn = start?.Get( "Rotation" ) is Vector4 q ? new System.Numerics.Quaternion( q.x, q.y, q.z, q.w ) : System.Numerics.Quaternion.Identity;
				var heading = System.Numerics.Vector3.Transform( System.Numerics.Vector3.Transform( System.Numerics.Vector3.UnitX, turn ), bodyTurn );
				var hurts = settings.Struct( "CollisionData" );
				string Effect( string name ) => settings.Struct( name )?.Object( "EmitterTemplate" ).Path is { } path ? ResourceUri( path, "prefab" ) : null;
				state.Shots.Add( new EnemyShot
				{
					Time = time,
					Bone = settings.String( "OwnerSocketName" ) is { } hand && hand != "None" ? (sockets.TryGetValue( hand, out var held ) ? held.Bone : hand) : null,
					Offset = settings.String( "OwnerSocketName" ) is { } from && from != "None" ? ToEngine( (start?.Vector( "Translation" ) ?? default) * size ) : Beside( start?.Vector( "Translation" ) ?? default ),
					Heading = ToEngineDirection( heading ).Normal,
					Aimed = (settings.String( "Orientation" ) ?? "").Contains( "OrientTo" ),
					Lobbed = settings.String( "LobType" ) is { } lob && !lob.EndsWith( "::None" ),
					Homing = settings.Bool( "bHomeToPlayer" ),
					TurnAcross = CurveKeys( settings.Object( "HorizontalHomingDegreeCurve" ).Path ),
					TurnUpDown = CurveKeys( settings.Object( "VerticalHomingDegreeCurve" ).Path ),
					Speed = settings.Float( "InitialSpeed" ) * size * Scale,
					TopSpeed = settings.Float( "MaxSpeed" ) * size * Scale,
					Life = settings.Float( "InitialLifeSpan", 5 ) is > 0 and var life ? life : 5,
					Fall = settings.Float( "GravityScale" ),
					Radius = MathF.Max( (hurts?.Vector( "Dimensions" ).x ?? 20) * size * Scale, 2 ),
					Damage = MathF.Max( hurts?.Float( "CollisionMagnitude", 1 ) ?? 1, 1 ) * HitDamage,
					EndsOnHit = settings.Bool( "bDestroyOnCollision", true ),
					Bounces = settings.Bool( "bShouldBounce" ),
					Bounciness = settings.Float( "Bounciness" ),
					Turns = settings.Bool( "bRotationFollowsVelocity" ),
					Model = settings.Object( "StaticMesh" ).Path is { } mesh ? ResourceUri( mesh, "vmdl" ) : null,
					ModelScale = (start?.Vector( "Scale3D", new Vector3( 1, 1, 1 ) ) ?? new Vector3( 1, 1, 1 )) * size,
					Trail = Effect( "PersistentParticleEmitter" ),
					Sound = SoundEventUri( settings.Object( "OnSpawnAudioEvent" ).Path ),
					HitEffect = Effect( "OnHitParticleEmitter" ),
					HitSound = SoundEventUri( settings.Object( "OnHitAudioEvent" ).Path ),
					ExpireEffect = Effect( "OnExpireParticleEmitter" ),
					ExpireSound = SoundEventUri( settings.Object( "OnExpireAudioEvent" ).Path )
				} );
			}
			state.Shots.Sort( ( a, b ) => a.Time.CompareTo( b.Time ) );

			var regions = read.Array( "CollisionRegionSettings" );
			for ( int i = 0; i < regions.Length; i++ )
			{
				if ( regions[i] is not UnrealProperties region ) continue;
				// A region hangs from the body, and is laid out in the body's terms: its length runs the way the body faces.
				var size3 = ToEngine( (Vector3)System.Numerics.Vector3.Transform( region.Vector( "Dimensions" ) * bodySize, bodyTurn ) ) * size;
				var made = new EnemyRegion
				{
					Center = Beside( region.Struct( "Transform" )?.Vector( "Translation" ) ?? default ),
					Extents = new Vector3( MathF.Abs( size3.x ), MathF.Abs( size3.y ), MathF.Abs( size3.z ) ),
					Damage = MathF.Max( region.Float( "CollisionMagnitude", 1 ), 1 ) * HitDamage
				};
				if ( windows.TryGetValue( i, out var window ) ) (made.From, made.Until) = window;
				state.Regions.Add( made );
			}
			enemy.States.Add( state );
		}
		return enemy.States.Count == 0 ? null : enemy;
	}

	/// <summary>
	/// The plainest of the animations named for something: the shortest name, and the first of those.
	/// </summary>
	static string Plainest( IEnumerable<string> names, string word ) =>
		names.Where( n => n.Contains( word, StringComparison.OrdinalIgnoreCase ) ).OrderBy( n => n.Length ).ThenBy( n => n, StringComparer.Ordinal ).FirstOrDefault();

	/// <summary>
	/// The sockets of a skinned mesh, its own and its skeleton's: each the bone it is on and its place on that bone.
	/// </summary>
	Dictionary<string, (string Bone, Vector3 Place, UnrealRotator Turn)> Sockets( string meshPath )
	{
		var sockets = new Dictionary<string, (string, Vector3, UnrealRotator)>( StringComparer.OrdinalIgnoreCase );
		try
		{
			var skeleton = Content.Find( meshPath, "SkeletalMesh" )?.Properties().Object( "Skeleton" ).Path;
			foreach ( var path in new[] { skeleton, meshPath } )
			{
				if ( path is null ) continue;
				var package = Content.Package( path.Split( '.' )[0] );
				if ( package is null ) continue;
				foreach ( var export in package.Exports )
				{
					if ( package.ClassName( export ) != "SkeletalMeshSocket" ) continue;
					var socket = new UnrealExport( package, export ).Properties();
					if ( socket.String( "SocketName" ) is { } name && socket.String( "BoneName" ) is { } bone ) sockets[name] = (bone, socket.Vector( "RelativeLocation" ), socket.Get<UnrealRotator>( "RelativeRotation" ));
				}
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"{meshPath} sockets: {e.Message}" );
		}
		return sockets;
	}

	/// <summary>
	/// The keys of a curve asset, each a time and the value there.
	/// </summary>
	List<Vector2> CurveKeys( string path )
	{
		var keys = new List<Vector2>();
		if ( path is null ) return keys;
		try
		{
			// A key is how it is joined to the next, in three bytes, then its time and its value.
			foreach ( var item in Content.Find( path, "CurveFloat" )?.Properties().Struct( "FloatCurve" )?.Array( "Keys" ) ?? [] )
				if ( item is byte[] { Length: >= 11 } key ) keys.Add( new Vector2( BitConverter.ToSingle( key, 3 ), BitConverter.ToSingle( key, 7 ) ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{path}: {e.Message}" );
		}
		return keys;
	}

	List<EnemyTrigger> Triggers( object[] read )
	{
		var triggers = new List<EnemyTrigger>();
		foreach ( var item in read )
		{
			if ( item is not UnrealProperties trigger ) continue;
			var made = new EnemyTrigger
			{
				Kinds = trigger.Int( "TriggerType" ),
				All = trigger.Bool( "bLogicalAndTrigger" ),
				Next = trigger.String( "NextStateName" ),
				Time = trigger.Float( "Time" ),
				Distance = trigger.Float( "Distance" ) * Scale,
				FromOrigin = (trigger.String( "DistanceTarget" ) ?? "").EndsWith( "::Origin" ),
				HitPoints = trigger.Float( "HitPoints" ),
				Point = trigger.Int( "SplinePointIndex" )
			};
			if ( trigger.Bool( "bChooseRandomNextState" ) && trigger.Get( "RandomNextState" ) is Dictionary<object, object> among )
				foreach ( var name in among.Keys ) made.Among.Add( name.ToString() );
			triggers.Add( made );
		}
		return triggers;
	}
}
