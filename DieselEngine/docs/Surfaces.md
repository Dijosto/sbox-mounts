# Surface properties

Authored collision-object `material` and visual-material `decal_material` values now map
to native s&box surfaces. No asset-name or texture-name guessing is used.

- Original `decal_material` strings remain available in parsed material definitions.
- Render materials bind `PhysicsSurfaceProperties`, allowing native hit responses.
- Static collision meshes carry per-triangle surface indices when their draw materials
  identify a response. An explicit collision material takes precedence.
- Unspecified collision surfaces fall back to the dominant mapped authored visual response.
- Convex compound props use one dominant surface for the body; they remain one physical
  object. Mixed-material hulls do not yet have independent per-shape surfaces.
- Scripted collision parts use their explicit collision material where present.
- Existing authored masses and source-density mass estimates are preserved.

Mappings include glass variants → glass, wood species → wood, sheet/hollow/chassis metal →
metal.sheet, cloth → fabric, paper → cardboard, foliage → grass, and human → flesh.
Concrete/stone, unspecified values and unsupported identities use the native default surface.

This integrates native footsteps, bullet impacts, friction and elasticity. It does not
reproduce original Wwise material-switch audio or original Diesel friction/restitution.
The native water surface mapping is not water-volume or buoyancy support.

## Verification

- Offline source regression: 934 authored hit-response material entries, 13 native categories,
  original identity retention and unknown-value fallback.
- `VerifySurfaces.csx`: rebuilt original bank-window/plank/phone/can models, physics shapes,
  collision-ray surface results and native footstep/bullet response availability.
- `VerifyPropPhysics.csx`: 15 props retain usable collision, single-body dynamics, authored
  mass checks, falling, impulse response and floor contact.

Fresh packaged-client verification passes with no editor project loaded. The test waits for
core surface registration: the client accepts scripts while the game is still loading, before
core surfaces are available. Response-resource availability is verified; exact original
PAYDAY sound reproduction and subjective listening comparisons are not claimed.
