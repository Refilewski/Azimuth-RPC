$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$source = Get-Content (Join-Path $root 'native\AzimuthRPC\AzimuthRpcMod.cpp') -Raw
$header = Get-Content (Join-Path $root 'native\AzimuthRPC\platform-sdk\fh2mod.h') -Raw
foreach ($needle in @('#include "fh2mod.h"', 'fh2mod_init(const FH2ModApi* api)',
    'api->register_mod(&info)', 'g_platformApi->game_base()', 'g_platformApi->log(g_registeredMod, message.c_str())',
    'FindFallbackCar(audio, car, recoveredAt)')) {
    if (-not $source.Contains($needle)) { throw "Missing platform contract: $needle" }
}
if ($source.Contains('FH2ML_Initialize') -or $source.Contains('g_hostApi')) { throw 'Legacy host ABI remains' }
if (-not $header.Contains('#define FH2MOD_API_VERSION 11')) { throw 'Wrong platform SDK header' }
$start = $source.IndexOf('fh2mod_init(const FH2ModApi* api)')
$trace = $source.IndexOf('fh2mod_init entered', $start)
$guard = $source.IndexOf('if (api == nullptr)', $start)
if ($start -lt 0 -or $trace -lt 0 -or $guard -lt 0 -or $trace -gt $guard) {
    throw 'The initializer must log entry before validating host API'
}
$initEnd = $source.IndexOf('BOOL WINAPI DllMain', $start)
if ($source.Substring($start, $initEnd - $start) -match 'return\s+[^0\s]') { throw 'fh2mod_init must always return 0' }
if (-not $source.Contains('ReadCarId(bytes.data(), id, reason, 0)')) { throw 'HUD car name must be parsed from the start of its buffer' }
foreach ($needle in @('if (!HudCodeAsExpected(imageBase))', 'api->add_setting(g_registeredMod, &row)',
    'g_platformApi->disable_hooks(g_registeredMod, g_hudHook)')) {
    if (-not $source.Contains($needle)) { throw "Missing platform rule: $needle" }
}
$build = Get-Content (Join-Path $root 'native\AzimuthRPC\build.ps1') -Raw
if (-not $build.Contains("@('DWrite.dll', 'd3dcompiler_47.dll')")) { throw 'Package must ship the platform under both DLL names' }
if ($source.Contains('VirtualQuery(')) { throw 'Use the platform game base, not process scanning' }
Write-Host 'FH2 Mod Platform API integration verified.'
