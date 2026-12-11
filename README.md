# NWNCX:EE plugins (Haze)

Native plugins for [NWNCX:EE](https://github.com/nwncxee/cx) (CX), the client extender for Neverwinter Nights:
Enhanced Edition. They were split out of CX at its maintainers' request: CX keeps the services and seams, and the
features live here.

| Plugin | What it does |
| --- | --- |
| `wake` | Water that reacts: wading bodies, footfalls, waterfalls, wind sea, shore break and foam that lingers |
| `ice` | Ponds and streams freeze while it snows and thaw after, turning solid near full freeze |
| `snow` | Lying snow with depth, carved by footprints and furrowed by bodies wading through it |
| `looks` | CX's optional surface looks |
| `grade` | Colour grade and outdoor distance haze |
| `bakebounce` | Lamp light bouncing once off nearby surfaces in the lightmap bake |
| `meshsmooth` | Mesh smoothing through CX's `cx.model` service |
| `transitions` | Tints every area transition in view, not only the one under the cursor |
| `aitex` | Upscales small textures and derives normal, height and roughness maps as they load (needs ONNX Runtime; not built by CI) |
| `dlss` | NVIDIA DLSS Super Resolution, Windows only (needs the NVIDIA NGX SDK; not built by CI) |
| `hellocs` | The smallest C# plugin, as a template |

Each plugin's design is in `docs/<id>.md`.

## What a plugin can do

These are native libraries. CX loads them into the game process with the game's full rights: a plugin is not
sandboxed. CX loads a plugin only when the master **Plugins** switch is on, the plugin's own switch is on, and a signed
`index.txt` vouches for every file of it byte for byte (or the player turned on developer mode). Only install plugins
from a source you trust, and check the index's signature.

## Layout

- `plugins/<id>/`: a plugin's source, `plugin.json` and GLSL.
- `sdk/`: the CX plugin SDK, vendored from CX at the commit in `sdk/CX_REVISION` (89ca0c7797f6). The
  C ABI (`sdk/cx_plugin.h`, `sdk/services/*.h`) belongs to CX; update it here only from a CX commit.
- `tools/`: building and signing.
- `tests/`: plugin checks that run without the game (`dotnet run --project tests/wake`).
- `examples/`: a shader-only plugin and a C plugin.

## Building

On Windows, from a Developer PowerShell with the .NET SDK that `global.json` names:

```powershell
.\tools\build.ps1 -Out dist
```

On Linux, cross-building with a CX checkout's Windows toolchain (run CX's `build-win.sh` there once):

```bash
nix develop <cx-checkout>#win -c tools/build-win.sh dist <cx-checkout>
```

CI builds every plugin without helpers for Windows on each push and uploads them unsigned.

## Releasing

1. Build, then review every file the release will carry.
2. Sign the index: `tools/sign-index.sh <plugins-folder> <private-key>` (or `tools/sign-index.ps1` on Windows). The
   key's public half must be in `packaging/plugin_signers` of the CX build that loads the plugins.
3. Authenticode-sign each `.dll` with a code-signing certificate before publishing, so antivirus heuristics do not
   flag new, unsigned native libraries.
4. Publish a `SHA256SUMS` with the release.

## License

MIT; see `LICENSE`. `dlss` also carries NVIDIA's DLSS SDK licence, and `aitex` ONNX Runtime's.
