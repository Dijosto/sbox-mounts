# Original effects and destruction debris

## Resource library

The mount indexes all **209** shipped `.effect` definitions as
`mount://payday/<original path>.pdeffect`. `PaydayEffectResource` retains the original XML,
texture dependency paths and unsupported stack-operator names. All **40** distinct texture
dependencies resolve to original installed DDS assets; no game data is copied into the repository.

All 209 definitions now have `entities/<original effect path>.prefab` resources,
under **PAYDAY Effects**. For example:

`mount://payday/entities/effects/particles/window/bank_window_vault.prefab`

The `PaydayEffect` component can also play an original effect path directly. It creates local,
cosmetic sprites using original texture atlas cells. Finite effects self-delete; disabling or
destroying the component cleans up its sprites. Default budget: 512 rendered billboards per
effect, 2,048 per scene. Excess particles are omitted in authored atom order.

## Playback coverage

Implemented common paths:

- Box position/velocity/size/age/angle initialization, aspect-size randomization and random atlas cells.
- Velocity integration, scaled-velocity curves, constant acceleration and angular velocity.
- Particle-age versus atom-time curves; size, color, opacity, rotation and animated atlas frames.
- Camera-facing sprites, normal/additive blending, centimetre-to-inch and axis conversion.
- Time/frequency-driven particle recycling with box/circle positions and normal velocity.
- Teleport/tick child effects, including event-only emitters; all 15 child dependencies resolve.
- Channel color/opacity initialization and scaling. Multiple billboards share one simulated particle.

Looping sequence effects follow their source's live skeletal attachment when a matching
skinned renderer/bone is available, falling back to the authored rest-pose anchor otherwise. Source disable
or destruction stops the owned effect hierarchy. `Stop()` clears particles and children;
re-enabling starts fresh. Finite parents wait for their children to finish. Child spawning
is bounded to 64 active effects per scene and four ancestor levels, with cycle rejection.

Additional playback:

- All 56 authored light visualizers use bounded native point lights, original color/range
  and multiplier curves. Ranges are converted from centimetres to inches.
- The authored `slghtr_van_junk` model visualizer loads its selected `g_box` geometry and
  material config. These are local cosmetic particles, not networked physical debris bodies.
- The original cigarette trail uses bounded position history and a native line renderer,
  original atlas crop, width/opacity curves, tessellation and normal-locked orientation.
- Four plane-collision operators and two world-collision operators use authored plane frames,
  radii and elasticity. World collision sweeps between simulated positions; collision events
  spawn original child effects. Contact chatter is suppressed for child spawning.
- Collision-triggered box/circle teleporters can recycle particles and reset trail history.
- Center-velocity and random-rotation initialization support the model/collision paths.
- `SourceRenderer`, `SourceAttachment` and `AttachmentOffset` expose live bone following
  to reusable effect callers. Local particle channels follow the moving emitter through
  `worldtransform`; existing detached finite sequence bursts remain detached.

Budgets: 8 lights per emitter, 32 per scene; 64 world traces per emitter update and 256
across scene emitter updates. Trace-budget exhaustion freezes that particle's attempted
movement instead of allowing an unchecked step through geometry. Trail history is capped
at 64 samples, with tessellation capped at 16. All extra visuals count toward existing
512-per-emitter/2,048-per-scene visual budgets and are owned by the emitter lifecycle.

This is a **partial Diesel particle interpreter**, not complete native effect reproduction.
Wind,
non-camera billboard orientations, authored emitter sounds, preroll and some channel/input
variants remain unsupported. Teleporter support covers constant-lifetime time triggers and
constant/key frequency triggers with box/circle positioners. Other positioners, channel modes,
tick jitter and exact orientation inheritance remain incomplete. Atlas stepping follows +X then +Y.
`UnsupportedOperators` reports unknown stack nodes, not every unsupported attribute variant.
Native point-light photometry, trail spline interpolation and collision response are compatibility
mappings, not a reconstruction of Diesel's renderer/physics solver. New collision events
require at least 0.5 inches/second incoming speed to suppress resting-contact noise.
The retained original XML and unsupported-operator list remain available for inspection.

## Asset sequence integration

`PaydayUnitState` runs immediate literal `effect` and eligible `spawn_unit` actions, following
literal `run_sequence` calls with cycle/depth/action limits. It resolves named `object(...)`,
`object_pos(...)`, `object_rot(...)` anchors from the original model's rest pose relative to
the unit's orientation object. Literal `v(...)` offsets are supported.

Effects are spawned before geometry rebuild, independently of the unit's enabled state, so
shattering a unit does not hide its burst. Existing live map-state updates play new effects;
silent state restoration does not replay historical bursts or debris.

Conditional/expression-valued actions, delayed actions,
named stop/fade operations and persistent-effect restoration on join are not implemented.
Door-specific components still use their existing interaction path.

## Physical debris

Only bodies explicitly authored with `template="debris"` are spawned. Each body gets its own
original graphics/collision subset, dynamic `ModelCollider` and `Rigidbody`; this is not one
combined prop or invented replacement geometry. Authored collision-object mass is retained
when present; absent mass defaults to one kilogram per collision object.

`spawn_unit` actions instantiate these bodies on the host. Each body model has a stable mounted
resource path for networking. Fragments are network-spawned when a session is active, capped
at 128 per scene, and removed after 15 seconds by default. Gravity/collisions move them;
source scripted impulses, constraints and recursive debris sequences remain unfinished.
Two-client physical-debris verification is pending.

Eight units containing authored debris bodies also have independent emitter prefabs under
**PAYDAY Debris**, e.g.:

`mount://payday/entities/debris/units/world/architecture/secret_stash/props/planks_debris.prefab`

## Verification

- `VerifyParticleFidelity.csx`: original world/plane collisions, collision child effects,
  models, trail and light playback, inspected captures, finite expiry, restart and source cleanup.
- `VerifyParticleAttachments.csx`: live bone translation/rotation, attachment offsets and
  cleanup on source destruction.
- `VerifyParticleBudgets.csx`: 40 requested lights stay at 32; 12 spark emitters stay within
  the 256-trace and 2,048-visual budgets.
- Full offline regression, mount build and existing loop/cascade/prefab/sequence checks pass.
- Fresh installed-client checks pass for fidelity, skeletal/embedded-prop attachments
  and budgets.
- Two installed-package clients pass replicated playback: the peer observed four roots,
  one light, four models, one trail, 42 collisions and 39 collision children. Host cleanup
  passes remote root/child/visual teardown. The host recorded 915 spark collisions and
  46 child spawns, plus 598 model/plane contacts; counts are local cosmetic simulation,
  not synchronized particle identities.
- Use the same installed package on both peers: mixing editor-streamed and installed
  assemblies caused initialization failures. See [multiplayer setup](../Tests/Multiplayer.md).
  Physical debris, special-NPC state and seamless connected-map reload still require
  separate two-client verification.

- `EffectVerification.cs`: all 209 definitions, 40 DDS dependencies, curve interpolation,
  invalid-number rejection, sequence attachments and five distinct plank bodies; full offline
  regression passes.
- `VerifyEffects.csx`: window and security-camera particle playback, texture presence,
  render captures, particle budget and disable cleanup.
- `VerifySequenceEffects.csx`: bank-window burst and plank destruction with five independently
  moving bodies, silent state restoration and debris lifetime cleanup.
- `VerifyEffectPrefabs.csx`: definition/prefab catalog loading and independent spawning.
- `VerifyLoopingEffects.csx`: drill recycling, recurring spark children, source following,
  stop/restart and cleanup on source disable/destruction.
- `VerifyEffectCascades.csx`: finite tick-child emission, frequency recycling and hierarchy cleanup.

Independent spawning, rendered playback, sequence integration, physical fragment motion,
silent restoration, looping, source following and cleanup pass in the standalone client.
The tests warm assets and sample short bursts during playback because the live client
continues advancing scenes between awaited script ticks. These bounded playback checks
do not establish full native visual fidelity.

Full Bank simulation stress check (`VerifyMapEffectStress.csx`): 3,393 model renderers,
32 simultaneous window-burst emitters, peak 2,048 particles, all finite emitters cleaned up.
The maximum measured simulation tick was 141.2 ms (including first-use work); this is a
budget/lifecycle result, not a smooth-frame-rate or GPU benchmark.

The physical-debris network fixture has only passed on the host; peer joining failed
during code-archive resolution and world setup. Its replication and remote cleanup remain
unverified. Reproduce with `SpawnNetworkEffects.csx`, `InspectNetworkEffects.csx` and
`CleanupNetworkEffects.csx`.
