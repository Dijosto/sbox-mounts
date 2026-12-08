using System;
using Doom.Wad;

namespace Doom;

/// <summary>
/// A thing type as a prefab: a sprite playing its spawn animation and a collision box if it's solid,
/// or a spawn point or teleport destination for things that aren't drawn. Built at the mount's
/// scale. Maps place instances and only set what depends on where they stand (sector light, tags).
/// </summary>
public sealed partial class ThingPrefabLoader( WadStack stack, ThingType type, SpriteFrame[] frames, SpriteCanvas? canvas, string spritePath ) : ResourceLoader<GameMount>
{
	private PrefabFile _prefab;

	protected override object Load()
	{
		float scale = Host.UnitScale;
		var sprite = spritePath is null ? null : GameResource.Load<Sprite>( spritePath );

		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, type.Name );
			var title = type.Name;

			switch ( type.Category )
			{
				case ThingCategory.Ammo when type.Id == 8:
					var pack = go.AddComponent<Backpack>();
					pack.DisplayName = "Backpack";
					pack.Amounts = stack.Ammo.Select( pool => pool.Clip ).ToArray();
					pack.Pools = stack.Ammo.Select( pool =>
						GameResource.Load<BaseAmmoResource>( Host.Url( pool.Path ) ) ).ToArray();
					pack.PickupSound = LoadSound( "DSITEMUP" );
					break;

				case ThingCategory.Ammo when AmmoPools.Pickup( type.Id ) is { Clips: > 0 } ammo:
					var pickup = go.AddComponent<AmmoPickup>();
					pickup.PickupSound = LoadSound( "DSITEMUP" );
					pickup.AmmoType = GameResource.Load<BaseAmmoResource>( Host.Url( stack.Ammo[ammo.Slot].Path ) );
					pickup.Amount = (int)Math.Min( int.MaxValue, (long)ammo.Clips * stack.Ammo[ammo.Slot].Clip );
					pickup.DisplayName = type.Name.Replace( '_', ' ' );
					break;

				case ThingCategory.Weapon when type.Id is StarterWeapon.Fist or StarterWeapon.Pistol || Weapon.IsPickup( type.Id ):
					title = AddWeapon( go ).DisplayName;
					break;

				case ThingCategory.Decoration when type.Id == 89:
					var shooter = go.AddComponent<SpawnShooter>();
					shooter.CubePath = Host.ThingPrefab( stack, SpawnCube.Cube.Id );
					shooter.Monsters = SpawnShooter.MonsterIds.Select( id => Host.ThingPrefab( stack, id ) ).ToArray();
					shooter.UnitScale = scale;
					shooter.WakeSound = LoadSound( "DSBOSSIT" );
					shooter.SpitSound = LoadSound( "DSBOSPIT" );
					break;

				case ThingCategory.Decoration when type == SpawnCube.Cube:
					var cube = go.AddComponent<SpawnCube>();
					cube.Speed = 10 * 35 * scale;
					cube.FirePath = Host.ThingPrefab( stack, SpawnCube.Fire.Id );
					cube.TravelSound = LoadSound( "DSBOSCUB" );
					cube.ArrivalSound = LoadSound( "DSTELEPT" );
					break;

				case ThingCategory.Effect when type == BrainExplosion.Type:
					go.AddComponent<BrainExplosion>();
					break;

				case ThingCategory.Effect:
					go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = type.Frames.Length * type.Tics / 35f;
					break;

				case ThingCategory.Projectile:
					var projectile = go.AddComponent<Projectile>();
					var (speed, step, launch) = type.Sprite switch
					{
						"FATB" => (10, 10, "DSSKEATK"),
						"BFS1" => (25, 100, (string)null),
						"MANF" => (20, 8, "DSFIRSHT"),
						"MISL" => (20, 20, "DSRLAUNC"),
						"PLSS" or "APLS" => (25, 5, "DSPLASMA"),
						"BAL2" => (10, 5, "DSFIRSHT"),
						"HETB" => (20, 10, null),
						"IFLM" => (40, 5, "DSINCBRN"),
						"VFLM" => (15, 5, "DSINCBRN"),
						"GBAL" => (15, 3, "DSFIRSHT"),
						"BAL7" => (15, 8, "DSFIRSHT"),
						_ => (10, 3, "DSFIRSHT")
					};
					projectile.Pierces = type == Projectile.Heatwave;
					if ( type == Projectile.Rocket ) projectile.BlastRadius = 128 * scale;
					if ( type == Projectile.IncineratorFlame ) projectile.FlightDuration = 17f / 35;
					if ( type == Projectile.VassagoFlame || type == Projectile.IncineratorFlame )
					{
						var fire = go.AddComponent<BurningImpact>();
						fire.Incinerator = type == Projectile.IncineratorFlame;
						fire.Range = (fire.Incinerator ? 64 : 128) * scale;
						fire.Crackles = [LoadSound( "DSINCHT1" ), LoadSound( "DSINCHT2" ), LoadSound( "DSINCHT3" )];
					}
					if ( type == Projectile.Tracer )
					{
						var trail = go.AddComponent<MissileTrail>();
						trail.SmokePath = Host.ThingPrefab( stack, Projectile.Smoke.Id );
						trail.UnitScale = scale;
					}
					if ( type == Projectile.BfgBall )
					{
						var spray = go.AddComponent<BfgSpray>();
						spray.Range = 1024 * scale;
						spray.FlashPath = Host.ThingPrefab( stack, Projectile.BfgFlash.Id );
					}
					projectile.Speed = speed * 35 * scale;
					projectile.DamageStep = step;
					projectile.ImpactDuration = type.Death.Frames.Length * type.Death.Tics / 35f;
					projectile.Radius = type.Radius * scale;
					if ( launch is not null ) projectile.LaunchSound = LoadSound( launch );
					if ( type != Projectile.IncineratorFlame ) projectile.ImpactSound = LoadSound( type.Sprite switch
					{
						"HETB" => "DSHETXPL",
						"BFS1" => "DSRXPLOD",
						"MISL" or "FATB" => "DSBAREXP",
						_ => "DSFIRXPL"
					} );
					break;

				case ThingCategory.Powerup when SupplyPickup.HandlesPowerup( type.Id ):
				case ThingCategory.Health or ThingCategory.Armor:
					var supply = go.AddComponent<SupplyPickup>();
					supply.ThingId = type.Id;
					if ( type.Id == 2022 && stack.InvulnerabilityMap is not null ) supply.GradingPath = Host.Url( InvulnerabilityTexture.AssetPath( stack.Primary.Name ), "vtex" );
					if ( type.Id == 2023 ) supply.FistPrefab = Host.ThingPrefab( stack, StarterWeapon.Fist );
					supply.PickupSound = LoadSound( type.Category == ThingCategory.Powerup || type.Id is 2013 or 83 ? "DSGETPOW" : "DSITEMUP" );
					break;

				case ThingCategory.Monster when Monster.Supports( type.Id ):
					AddMonster( go, scale );
					break;

				case ThingCategory.Monster when type.Id == 88:
					var brain = go.AddComponent<BossBrain>();
					brain.Health = type.Health;
					brain.ExplosionPath = Host.ThingPrefab( stack, BrainExplosion.Type.Id );
					brain.UnitScale = scale;
					brain.PainSound = LoadSound( "DSBOSPN" );
					brain.DeathSound = LoadSound( "DSBOSDTH" );
					break;

				case ThingCategory.Monster when type.Id == 72:
					var keen = go.AddComponent<CommanderKeen>();
					keen.Health = type.Health;
					keen.DeathSound = LoadSound( "DSKEENDT" );
					keen.PainSound = LoadSound( "DSKEENPN" );
					break;

				case ThingCategory.Decoration when type is AmbientSound.Definition emitter:
					var ambient = go.AddComponent<AmbientSound>();
					ambient.Clip = LoadSound( emitter.Sound );
					ambient.Repeat = emitter.Repeat;
					ambient.Global = emitter.Global;
					ambient.Interval = emitter.Duration / 35f;
					ambient.UnitScale = scale;
					break;

				case ThingCategory.Light when type == BreakableLamp.Type:
					go.NetworkMode = NetworkMode.Object;
					var lamp = go.AddComponent<BreakableLamp>();
					lamp.Health = type.Health;
					lamp.BreakSound = LoadSound( "DSBREAK" );
					break;

				case ThingCategory.Key:
					var key = go.AddComponent<KeyPickup>();
					key.Item = type.Key;
					key.PickupSound = LoadSound( "DSITEMUP" );
					break;

				case ThingCategory.PlayerStart:
					{
						var spawn = go.AddComponent<SpawnPoint>();
						spawn.Priority = 4 - (type.Id - 1);
						break;
					}

				case ThingCategory.DeathmatchStart:
					{
						var spawn = go.AddComponent<SpawnPoint>();
						go.Tags.Add( "deathmatch" );
						break;
					}

				case ThingCategory.TeleportDestination:
					go.AddComponent<TeleportDestination>();
					break;

			}

			if ( type.Category is ThingCategory.Ammo or ThingCategory.Key or ThingCategory.Health or ThingCategory.Armor || Weapon.IsPickup( type.Id ) || SupplyPickup.HandlesPowerup( type.Id ) )
			{
				go.NetworkMode = NetworkMode.Object;
				if ( type.Category == ThingCategory.Ammo ) go.AddComponent<TouchPickup>();
				var trigger = go.AddComponent<BoxCollider>();
				trigger.IsTrigger = true;
				trigger.Scale = new Vector3( type.Radius * 2, type.Radius * 2, type.Height ) * scale;
				trigger.Center = Vector3.Up * trigger.Scale.z * 0.5f;
			}

			if ( type.Name == "barrel" )
			{
				var rigidbody = go.AddComponent<Rigidbody>();
				rigidbody.Locking = new PhysicsLock()
				{
					Pitch = true,
					Yaw = true,
					Roll = true
				};
				rigidbody.MassOverride = 30f;
			}

			if ( sprite is not null && frames is { Length: > 0 } && canvas is { } c )
			{
				var first = frames[0];
				bool bright = (type.Flags & ThingTypeFlags.Bright) != 0;

				// The renderer fits the texture into Size keeping its aspect ratio, so a square of the
				// canvas's longest side gives one texel per map unit. Every frame shares the canvas, so
				// they all line up on the origin.
				var renderer = go.AddComponent<SpriteRenderer>();
				renderer.Sprite = sprite;
				if ( sprite.Animations.Count >= 8 )
				{
					renderer.PlaybackSpeed = 0;
					go.AddComponent<DirectionalSprite>().Renderer = renderer;
				}
				renderer.Size = new Vector2( Math.Max( c.Width, c.Height ) ) * scale;
				renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
				renderer.Billboard = SpriteRenderer.BillboardMode.YOnly;
				renderer.Opaque = true;
				if ( type.Id == 58 ) FuzzSprite.Apply( renderer );
				renderer.IsSorted = true;
				renderer.Shadows = type.Category is not (ThingCategory.Projectile or ThingCategory.Effect) && type.Id != 58;

				// Full bright frames ignore sector light; maps tint the rest by their sector's light.
				renderer.Lighting = !bright;

				if ( (type.Flags & ThingTypeFlags.Solid) != 0 )
				{
					var box = go.AddComponent<BoxCollider>();
					bool useHull = type == BreakableLamp.Type || type.Category == ThingCategory.Monster || stack.Decorations.ContainsKey( type.Id );
					float width = useHull ? type.Radius * 2 : first.Patch.Width;
					float height = useHull ? type.Height : first.Patch.Height;
					box.Scale = new Vector3( width, width, height ) * scale;
					box.Center = Vector3.Up * height * 0.5f * scale;
					box.Static = !go.Components.TryGet<Rigidbody>( out _ );
				}
			}

			builder.WithMetadata( "Title", title );

			if ( (type.Flags & ThingTypeFlags.Explosive) != 0 )
			{
				var barrel = go.AddComponent<ExplosiveBarrel>();
				barrel.Health = type.Health;
				barrel.Radius = 128f * scale;
				barrel.ExplodeSound = LoadSound( "DSBAREXP" );
			}
		}

		return _prefab = builder.Create()
			?? throw new InvalidOperationException( $"{Path}: could not create the thing prefab." );
	}

	private SoundEvent LoadSound( string lump )
	{
		if ( stack.FindSound( lump, out var owner ) is null ) return null;
		return GameResource.Load<SoundEvent>( Host.Url( GameMount.SoundEventPath( owner.Name, lump ) ) );
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}
