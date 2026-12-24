# Third-party notices

Plappy is licensed under the GNU General Public License v3.0 (see `LICENSE`). It contains code adapted from these projects, all under the same license:

| Project | What | Where |
| --- | --- | --- |
| [VFXEditor](https://github.com/0ceal0t/Dalamud-VFXEditor) (GPL-3.0) | Loading and sampling Havok animations, by way of Universal Mod Converter and Instant Edit | `Plappy/Game/Havok.cs` |
| [VFXEditor](https://github.com/0ceal0t/Dalamud-VFXEditor) (GPL-3.0) | The layout of animation files, by way of Universal Mod Converter | `Plappy/Library/ClipMove.cs` |
| [Brio](https://github.com/Etheirys/Brio) (GPL-3.0) | Spawning actors in GPose and the guard over the game's height update, by way of Instant Pose | `Plappy/Game/PartnerSpawner.cs` |
| [Brio](https://github.com/Etheirys/Brio) (GPL-3.0) | The camera's projection for a gizmo, by way of Instant Pose | `Plappy/Game/GameCamera.cs` |

It links against:

| Library | License |
| --- | --- |
| [Penumbra.Api](https://github.com/Ottermandias/Penumbra.Api) | MIT |
| [LinkUi](https://github.com/link-0402/LinkUi) | GPL-3.0 |
| Dalamud, FFXIVClientStructs and Lumina | provided by Dalamud at run time |

Plappy talks to Penumbra, Glamourer, Simple Heels and Slappy & Grabby through their public interfaces and contains none of their code.
