# Snow you stand in (plugin `snow`)

Lying snow with real depth: a layer of its own over the walkable ground, carved by the footprint field, thinned toward
walls, water and shelter, and ploughed into furrows by bodies wading through it. It used to be built into CX
(`weather.snowlayer*`); it is now the native plugin in `plugins/snow/`, and CX keeps only the three services it
reaches CX through.

## Settings

Under Graphics > Plugins > Snow you stand in, saved as `plugin_snow.<key>`:

| key | row | kind | default | tier | notes |
|---|---|---|---|---|---|
| `standin` | Snow you stand in | toggle | on | advanced | was `weather.snowlayer` |
| `depth` | Snow depth you stand in (cm) | slider 0–40 step 1 | 15 | advanced | was `weather.snowlayerdepth` |
| `buildtime` | Snow depth build-up time (s) | slider 60–7200 step 60 | 1200 | advanced | was `weather.snowlayertime` |
| `slot` | Server snow depth slot | choice Off, 1–16 | 5 | user, per server, server may hold | was `weather.snowlayerslot` (chat only, default 0) |

`slot` is the `SetShaderUniformInt` slot a server sends the area's snow depth on, in cm. It is kept per server address,
so each server the player visits remembers its own slot, and a server may hold it through `cx_policy` under
`plugin_snow.slot`. Off keeps the depth local (`depth` and `buildtime`). The default is 5 (`SHADER_UNIFORM_5`): on a
server that sends nothing there, the slot reads 0 cm and no layer stands until the player picks Off.

Commands: `/snow` says the layer's depth, its ground map and what the server holds; `/snowcheck` runs the plugin's own
checks (the raster, settle and lift of the ground map, the rings, the fill and the server follow, the furrow, the
stages it hands over, and snow on clothes).

## Water

Snow never settles on water. Once the ground map is rastered, every texel where CX's water surface map (cx.water v2
`surface_cover`) has water at or over the ground's top, within 10 cm, loses its snow: a stream or pond bed, the sea
floor, and the bank at the waterline. The layer then thins to nothing over the last 0.75 m, as it does toward a wall.
A bridge deck well above the water keeps its snow. A new water map (`surface_serial`) re-rasters at once. A CX without
cx.water v2 keeps the old behaviour.

## Snow on clothes

`Coat.cs` keeps a coat of snow per creature near the focus (40 m, up to 64 a frame, 128 tracked, keyed by cx.creature's
body id in a preallocated table; a body not listed for 30 s is let go). While snow falls outdoors (cx.weather: on, not
an interior, kind snow, density above 0) a standing body's coat builds toward the coverage knob in about four minutes of
heavy snow at build rate 1 (the rate is `0.2 + density`, so light snow builds slowly); a body that is down builds six
times faster and up to full, nearly buried. Down means the body's damagelevels.2da row (cx.creature's
`CX_CREATURE_LEVEL_OF`, as the server sets it) is one of the `coatdown` rows, by default 5 (dead) and Haze's bleed-out
and stabilized rows 17-21; on a CX that sends no row, `CX_CREATURE_DOWN` (dead) decides. Indoors
or once the snow stops a full coat melts off in 90 s. A body faster than 2.5 m/s sheds 0.004 a second for every m/s
over. Each frame's value goes to CX through cx.creature v2 `set_coat`, which carries it to the body's lit opaque and
cutout parts and to everything riding it (head, weapon, a VFX hat).

`glsl/coat_slot.glsl` fills the lit stage's `coat` slot: snow on up-facing normals (a smoothstep on the normal's z whose
threshold the coat lowers, broken by noise in the part's own frame), never on a face looking down, with a few grains
that catch the light, rougher and non-metallic.

| key | row | kind | default | tier |
|---|---|---|---|---|
| `coat` | Snow on clothes | toggle | on | user |
| `coatrate` | Snow on clothes build rate | slider 0.25–4 step 0.25 | 1 | advanced |
| `coatmax` | Snow on clothes coverage | slider 0.1–1 step 0.05 | 0.6 | advanced |
| `coatdown` | Snow on clothes: down rows | text | `5,17-21` | advanced |

`/snow` adds the bodies tracked, how many are down and the deepest coat; `/snowcheck` checks the build, the melt, the
shed, the fallen's boost and the table.

## Services

### cx.weather (v1) — `sdk/services/cx_weather.h`

Read-only weather: `state()` (precipitation kind and density, the wet, snow and ice shown, the cover knob, the area
wind, the on/interior/tileset flags) and `scriptable_int` / `scriptable_float` (NWScript's shader uniform slots 1..16).
No temperature or season: CX reads no such engine value.

| point | context | fires |
|---|---|---|
| `cx.weather.surface` | `CxWeatherSurfaceCtx` | once a frame as the lying weather integrates; an AFTER may raise `snow` (the cover) |
| `cx.weather.edge` | `CxWeatherEdgeCtx` | the lying weather cleared at an area edge, or an area load returned / the player was placed |

### cx.snow (v1) — `sdk/services/cx_snow.h`

What other systems read: `set_depth` / `depth`, `set_grass_buried` (the grass culls that share by rank), and
`provide` / `depth_at` (snow over a world point, answered by the providing plugin). The ground the layer stands on, cold:
`ground_serial`, `ground_scene`, `ground_cell`, `ground_cells`, `walk_faces` (each walkmesh cell's own faces, with its
surfacemat row) and `tile_tris` (the drawn tile triangles), plus `focus`. The footprint field, per footfall:
`track_press` and `track_bounds`.

| point | context | fires |
|---|---|---|
| `cx.snow.stride` | `CxSnowStrideCtx` | after each new footfall a creature makes (from the foot geometry, or the stand-in stamp) |

### cx.pass (v1; v2 adds the compute step, see [wake.md](wake.md); v3 the translucent point) — `sdk/services/cx_pass.h`

A plugin's own Vulkan pass: `declare` (init only) names the pass, its insertion point, its GLSL (CX includes by name),
its inputs (`CX_PASS_LIT`: CX's lit world terms and, while lighting is on, the cluster light SSBOs), its data image's
sampler and its vec4 uniforms. Each frame CX calls the pass's `record` at its point; inside it `set` stages uniforms
and `draw` draws vertices with no vertex input. `image` hands over the data image, copied when its generation changes.

Insertion points: `after.deferred_lights` (after the deferred lights, the sky fog and the coverage layer, ahead of the
grass; draws into the lit scene colour testing and writing the scene depth) and, v3, `after.transparent` (after the
blended class and the water, ahead of the glow, air, particles and weather; draws blend straight alpha over the scene,
test the depth and write none; with `CX_PASS_SCENE` the stages may read `uFbColor` and `uFbDepth`, a copy of the scene
taken only on frames the pass draws, into the water snapshot's own images).

Limits of v1: one pass per plugin per point, triangles without culling or blending, 16 vec4 uniforms, one 2D data image
(R32F, RG32F or RGBA32F, linear and clamped, unit 28), no G-buffer or normals as sampled inputs. A program that does not
build is logged once and its pass sits the session out.

## Seams in CX

- `managed/Alloy/AlloyRenderer.VkPasses.cs`: the plugin passes at `after.deferred_lights`, where the snow layer drew,
  and at `after.transparent`, after the water.
- `managed/Alloy/Pass/Weather.Surface.cs`: `cx.weather.surface` after the cover integrates; `cx.weather.edge` (cleared)
  where the arrival surface clears.
- `managed/Alloy/Pass/Weather.cs`: `cx.weather.edge` (arrived) after the area load and at placement.
- `managed/Alloy/Pass/Weather.Tracks.cs`, `Weather.Feet.cs`: `cx.snow.stride` after each new footfall.
- `managed/Alloy/Pass/GrassField.cs`: the grass reads `cx.snow`'s buried share.
- `managed/Alloy/Pass/Weather.SnowSeams.cs` holds the seams' bodies and the footprint field's press.
