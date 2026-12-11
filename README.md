# Mega 10X Pay — Unity

The Unity (C#) version of Mega 10X Pay, rebuilt from the PixiJS game in `Desktop\Mega10XPay`.
Same art, same odds and paytable, same screen layout and effects. It runs on Unity's own UI
system with no PixiJS or JavaScript.

## Open and play

1. Open this folder in **Unity 6 LTS** (Unity Hub → Add → this folder).
2. On first open, setup runs on its own. It creates the scene, sprite atlases and player
   settings. To run it again, use **Mega 10X Pay → Run Project Setup**.
3. Open `Assets/Mega10X/Scenes/Main.unity` and press **Play**.

To build for Windows, use **Mega 10X Pay → Build Windows Player**. The output goes to
`Builds/Windows/Mega10XPay.exe`.

## Automated tests

- **Game logic** (odds, payouts, wilds, losses, RTP config, Player Rewards). These run without Unity:

  ```
  cd Assets\Mega10X\Scripts\Core\Tests~
  C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /out:EngineTests.exe ..\Mega10xEngine.cs EngineTests.cs
  EngineTests.exe 2000000
  ```

- **Full play-through** in the built game. Run
  `Mega10XPay.exe -mega10x-selftest SelfTest`. It plays a loss, a multiplied big win, a cherry
  win, opens the menu and every info tab, runs autoplay and triggers "Insufficient balance".
  It saves a screenshot of each step and `results.txt` to `SelfTest\`. The exit code is 0 when
  every check passes.

## Layout

| Path | What it is |
|---|---|
| `Assets/Mega10X/Scripts/Core/Mega10xEngine.cs` | Game logic: RNG, paytable, wild multipliers, RTP control, Player Rewards. Ported line by line from `api.ts`; no Unity dependency. |
| `Scripts/Runtime/Game/Mega10XPayGame.cs` | Main controller: loading, spin flow, balance, autoplay, control bar. |
| `Scripts/Runtime/Game/SlotScene.cs` | The machine: background, reels, frame glow, payline, BET/WIN readouts. |
| `Scripts/Runtime/Game/ReelView.cs` | One reel: scrolling strip, half-stop landings, win pulse. Uses a pool of 5 images per reel. |
| `Scripts/Runtime/Game/WinEffects.cs` | Multiplier stamp and coin shower (a pool of 70 coins). |
| `Scripts/Runtime/Game/SoundEngine.cs` | Generated reel, stop and win sounds, plus optional music. |
| `Scripts/Runtime/UI/*` | Loading screen, menu, rules popup, 3D buttons, procedurally drawn glow and shape textures. |
| `Scripts/Editor/*` | Texture import settings, project setup, build commands. |
| `Resources/Mega10X/Symbols`, `Resources/Mega10X/UI` | The game's art, converted from WebP to lossless PNG (Unity can't import WebP). |
| `Art/CardAnimation`, `Prefabs/LobbyCard.prefab` | The 16-frame lobby-card animation. The game screen itself doesn't use it. |

## Optional files

- **Background music:** add the track as `Assets/Mega10X/Resources/Mega10X/Audio/BackgroundMusic.mp3`.
  The web build played `what-s-next-nick-petrov-main-version-48836-02-22.mp3`, which wasn't
  in the project.
- **LCD digits:** add `Digital-7.ttf` as `Assets/Mega10X/Resources/Mega10X/Fonts/Digital-7.ttf`.
  Without it, BET/WIN use Unity's built-in font.
- **Backend:** set **Api Base Url** on the `Mega10XPay` object to log spins to the admin
  dashboard, as the web build did.

## Differences from the web build

- **Home** restarts the game, because this build has no lobby to return to.
- **Jackpot bar:** not shown, as in the PixiJS build, where it needed a backend.
- **Rewards and RTP config:** Player Rewards and the server-synced RTP config wait for a
  backend integration. The logic is ported and tested.
