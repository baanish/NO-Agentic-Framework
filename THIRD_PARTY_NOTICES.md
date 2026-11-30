# Third-party notices

The `NoAgenticFramework.Runner` tool package carries the components below beside the framework's own runner and plugin. Each is used under the MIT License, whose text follows the list.

| Component | Files in the package | Copyright | Source |
| --- | --- | --- | --- |
| .NET Compiler Platform (Roslyn): `Microsoft.CodeAnalysis.Common` 4.14.0, `Microsoft.CodeAnalysis.CSharp` 4.14.0 | `Microsoft.CodeAnalysis.dll`, `Microsoft.CodeAnalysis.CSharp.dll` | Copyright (c) .NET Foundation and Contributors | https://github.com/dotnet/roslyn |
| `System.Collections.Immutable` 9.0.0 | `System.Collections.Immutable.dll` | Copyright (c) .NET Foundation and Contributors | https://github.com/dotnet/runtime |
| `System.Reflection.Metadata` 9.0.0 | `System.Reflection.Metadata.dll` | Copyright (c) .NET Foundation and Contributors | https://github.com/dotnet/runtime |

The two `System.*` packages also ship dotnet/runtime's own `THIRD-PARTY-NOTICES.TXT`, for code that repository incorporates: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT.

## Adapted code

- **notestpilot**, https://github.com/clankagent/notestpilot, MIT, Copyright (c) 2026 clankagent. The plugin's headless client (`src/NoAgenticFramework/HeadlessClient.cs`) adapts two of its fixes: claiming the command-line start so a headless game doesn't start its own dedicated server, and an empty camera for the camera-less waiting scene. Its multiplayer test harness also informed the private loopback group: assertions across peers, an error on any peer counting against the run, and its list of known game noise.

## Credited, no code copied

- **NO-Autopilot**, https://github.com/qwerty1423/no-autopilot-mod, MIT (its LICENSE lists qwerty1423 and NOAutopilot contributors, copybit, the MechJeb contributors and Aeriicatmeow). Its autoland patches showed which `PilotPlayerState` cleanup the game's AI hand-off must avoid; the plugin avoids it without a patch and copies none of its code.

## Not carried

The plugin runs inside the player's own game and references, without shipping, the game's assemblies, BepInEx 5, HarmonyX (`0Harmony`), Mirage, Rewired, UniTask, Newtonsoft.Json and Unity's modules. The runner uses the .NET 8 runtime installed on the machine. NOBlackBox, which has no license, is never copied: the framework only points its recording output into the run folder.

## MIT License

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors
Copyright (c) 2026 clankagent

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
