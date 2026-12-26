# Eclipse Island Alpha 8.11 — Windows validation

This is a development build, not an automatic-update release. Do not overwrite a working signed beta until the manual checks below are complete. Save the Windows Actions artifact into a separate test folder, close the running instance of Eclipse, and launch the test executable. The standalone app shares its settings with earlier standalone versions, so back up preferences first.

## Performance and appearance

- Open Settings → Performance (or Open Control Center → Performance). Compare CPU and RAM with Task Manager over a few updates. Expect differences in sampling time and memory definitions.
- Confirm the dark vertical scrollbar moves through the entire performance/settings page, including after closing Control Center.
- Toggle resource monitoring off and back on; graphs should clear and resume. Toggle safe mode and confirm automatic measurements pause.
- Verify Spotify volume, seek, playback, album tint, hover expansion, drag, hide, tray restore and exit.
- Compare Eclipse CPU and RAM with the preceding build at idle, with music playing and during a game; report measurements rather than assuming the adaptive polling changes reduced usage on every PC.

## Optional game frame interval capture

Use an official PresentMon console release from https://github.com/GameTechDev/PresentMon/releases. A capture limited to the game is recommended. For a compatible console version, run a command like:

```powershell
.\PresentMon.exe --process_name Game.exe --output_file "$env:USERPROFILE\eclipse-frames.csv"
```

Replace the executable names with the actual PresentMon filename and game's process name. Start the game and capture, then in Eclipse's Performance section choose **Connect PresentMon CSV** and select the file. Enter the exact game executable name including .exe.

The CSV must contain Application, ProcessID, SwapChainAddress and MsBetweenPresents. If the selected version produces another schema, use a compatible recording mode. Reference: https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md

Check the reported presented FPS, mean frame interval, P95 interval and recent interval graph; these do not claim to measure displayed FPS or monitor refresh rate. Stop the capture or exit the chosen game and confirm the display becomes stale. Try a different application name and verify it does not show another game's samples.

## Optional CPU temperature

Start HWiNFO's sensor CSV logging, saving to a local fixed drive. In Eclipse choose **Connect HWiNFO CSV**, then select the specific Celsius CPU temperature column; for a Ryzen CPU, the Tctl/Tdie reading is often the appropriate one if exposed. Verify against the same HWiNFO sensor. Pause logging and confirm stale status, disconnect, and verify unrelated CSV columns are not guessed as CPU readings.

Both external logs are optional, selected by the local user, and are read in bounded portions only while the Performance page is visible. Eclipse does not start collectors or upload capture content.

## Release gate

Do not publish the signed beta until Windows regression is accepted and prior functionality is checked. The stable release channel, Cloudflare and owner authentication remain unchanged. 
