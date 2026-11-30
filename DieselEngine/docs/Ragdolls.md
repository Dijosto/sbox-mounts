# Authored character ragdolls

79 browser character models expose authored articulated physics: 13 bodies and 12 joints
per model. Models without a complete authored corpse graph retain `NeverRagdoll`; no
generic humanoid physics is invented for masks, hands or unsupported characters.

The importer reads dormant `corpse`/`ragdoll` bodies separately from living hitboxes.
It retains skeletal bindings, shape bounds, per-shape masses, linear/angular damping,
joint pivots and axes, hinge limits and twist limits. Sphere/capsule shapes use native
primitives; other supported shapes use convex hulls. All 33 NPC death prefabs use these
models through the shared `BaseNpc` corpse path, which copies the current skeletal pose.
Living damage hitboxes and Bulldozer armor hitboxes remain independent.

## Compatibility boundaries

- Native ball joints have a circular swing cone. Diesel's two cone angles are reduced
  to the smaller angle and capped at 89 degrees.
- Collision padding, authored per-body friction/restitution overrides, solver-specific
  constraint damping, collision-class masks and script collision callbacks are not reproduced.
  Bodies use the native flesh surface; directly connected bodies do not collide.
- Original body mass is preserved, including the 149 kg SWAT total.
- This is passive articulated physics, not authored death animation or active ragdoll behavior.
- Two-client corpse replication has not been verified.

## Verification

`Tests/VerifyRagdolls.csx` checks all 79 browser models for complete bodies/joints,
positive masses, six-second falls, impulses, floor contact and bounded articulation.
`Tests/VerifyNpcRagdolls.csx` kills all 33 NPC prefabs, checks all 13 body positions
against the pre-death skeleton, then checks falling and stability. The SWAT corpse
render is captured for inspection. Fixtures use disposable scenes.

Editor, offline and packaged-client checks pass for all 79 browser models and all
33 NPC deaths, including pose handoff, falling and stability. The client SWAT corpse
capture was inspected.
