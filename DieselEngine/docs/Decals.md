# Original projected decals

The mount exposes **152 native `.decal` resources and 95 reusable prefabs**:

- 19 impact/blood-spatter types, each with four original atlas variants (76 definitions).
- 76 environmental decal material slots, with original diffuse/opacity/normal textures.

Paths:

- `mount://payday/decals/bullet_hit_wood/0.decal`
- `mount://payday/entities/decals/bullet_hit_wood.prefab`
- Environmental resources: `decals/environment/<material-config>/<slot-hash>/0.decal`,
  and the matching `entities/decals/environment/...prefab`.
- `mount://payday/settings/decals.pddecals` retains the original settings XML and decal names.

## Playback

`PaydayDecal` projects native decals using original atlas crops, normal maps, centimetre-to-inch
sizes, random rotation, sustain time and release fade. It clears its projector on disable,
restarts on re-enable, and removes the object when a finite mark expires or its native
transient projector is culled. The scene budget is 200 PAYDAY decal components.

Environmental prefabs are persistent. Their material configs do not provide projector sizes,
so these standalone resources default to an editable 16-inch square with four-inch depth.
Scale/rotate the prefab to fit the intended receiver. Authored map decal geometry remains
the source of map placement and dimensions.

`PaydayDecal.Project(scene, material, eventName, position, normal)` resolves the original
material/event response table, e.g. `"wood"` / `"bullet_hit"` or `"metal"` / `"blood_spatter"`.
It returns a local cosmetic GameObject, or null for unknown/blank responses. Callers can
parent it to their hit receiver. This is an opt-in API: weapons continue using their existing
native surface impacts; original decal selection is not automatically installed globally.

## Fidelity boundaries

- The shipped XML has one missing closing-tag delimiter. Only that malformed closing-tag
  pattern is repaired for parsing; the retained source text is unchanged.
- Blank/debug types are not offered as visible prefabs.
- Atlas color/alpha are retained; R8A8 normals are converted to RGB tangent normals.
  Separate environmental opacity textures supply the red-channel mask.
- Native projection approximates Diesel's planar/linear modes. Original pool memory limits,
  minimum-spacing rules and redirected particle effects are retained in the source XML,
  but are not executed by the decal projector.
- Diesel-specific bullet-decal shading, wetness and any external blood tint are not reproduced.
  Render verification shows original spatter silhouettes; it does not establish full shader parity.
- Network replication is not verified. The projection API intentionally creates local cosmetics.

## Verification

`DecalVerification.cs` checks all 19 types, 76 variants, 66 material/event mappings, DDS
dependencies, dimensions, lifetimes, blank responses and source retention.

`VerifyDecals.csx` loads all 152 native definitions and 95 prefabs, renders five original
impact/spatter projectors, checks disable/restart and lifetime cleanup, verifies persistent
environmental projectors, and exercises the 200-component budget with 205 requested emitters.
Editor checks, the complete offline regression and fresh packaged-client verification pass.
The first client prefab load preceded completion of game/mount initialization; loading and
spawning succeeded after initialization. The installed-client capture was inspected, and the
205-emitter request remained within budget (199 active native projectors at sampling).
