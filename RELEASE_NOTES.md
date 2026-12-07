# AzimuthRPC for Azimuth 1.0.4

Support for Azimuth 1.0.4 and the move of the native DLL to FH2 Mod Platform.

- The native DLL is now an FH2 Mod Platform mod (`fh2-mods/AzimuthRPC.dll`) instead of an FH2ML mod.
- The zip ships the official FH2 Mod Platform 2.9.2 as both `DWrite.dll` and `d3dcompiler_47.dll`. Azimuth 1.0.3 and later, including 1.0.4, load only `DWrite.dll`.
- The DLL no longer gives up when it starts before the game is loaded; it waits for it.
- EXE and DLL: cars with long internal names (16 characters or more, such as `FOR_MustangCL_15`) are now read correctly.
- Native DLL: the current car is read from the car shown on the HUD. If that is not available, it uses the same source as the EXE.
- Native DLL: Rich Presence can be switched on and off in game, in Pause > MODS > YOUR MODS > AzimuthRPC.
- Native DLL: no longer needs the Visual C++ Redistributable.
- EXE and DLL: if the usual car ID field cannot be read, a limited search looks for one unambiguous car ID nearby.

## Installing the DLL version

Extract `AzimuthRPC-FH2ModPlatform.zip` next to `azimuth.exe`. If you used the older FH2ML version, remove `mods/azimuth-rpc` first. Keep newer platform files if another mod already installed them. Do not run the EXE and the DLL together.

## Compatibility

Targets FH2 Xbox One 1.0.0.64 through Azimuth. No existing memory offsets changed.

A test build of the DLL ran in game on Azimuth 1.0.4 with Extra Options 0.4.4 and showed the car, speed, location, pause and Photo Mode correctly. Long car names, the in-game switch and the EXE have passed automated tests but have not been checked in game on 1.0.4 yet; if a car is missing or wrong, please report it with a reviewed `%LOCALAPPDATA%\AzimuthRPC\logs\AzimuthRPC.log` and `fh2-mods/platform.log`.
