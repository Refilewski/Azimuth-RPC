// Runs the mod's own code against synthetic memory. No game and no Discord.
#include "AzimuthRpcMod.cpp"

#include <cstdlib>

namespace
{
int g_failures = 0;
int g_enableCalls = 0;
int g_disableCalls = 0;
int g_rowValue = -1;
FH2SettingChangedFn g_rowChanged = nullptr;

void Check(const bool ok, const char* name)
{
    std::printf("%s %s\n", ok ? "PASS" : "FAIL", name);
    if (!ok)
        ++g_failures;
}

struct GameString
{
    union
    {
        char text[16];
        const char* heap;
    };
    std::uint64_t length;
    std::uint64_t capacity;
};
static_assert(sizeof(GameString) == 32);

GameString Inline(const char* id)
{
    GameString value{};
    value.length = std::strlen(id);
    value.capacity = 15;
    std::memcpy(value.text, id, static_cast<std::size_t>(value.length));
    return value;
}

GameString Heap(const char* id)
{
    GameString value{};
    value.heap = id;
    value.length = std::strlen(id);
    value.capacity = 31;
    return value;
}

std::string Read(const GameString& value, std::string& reason)
{
    std::string id;
    return ReadCarString(reinterpret_cast<std::uintptr_t>(&value), id, reason) ? id : std::string{};
}

void TestCarStrings()
{
    alignas(8) static const char mustang[] = "FOR_MustangCL_15";
    alignas(8) static const char broken[] = "FOR_Mustang!L_15";
    std::string reason;
    Check(Read(Inline("TOY_SupraRZ_98"), reason) == "TOY_SupraRZ_98" && reason == "ok", "short car name is read inline");
    Check(Read(Heap(mustang), reason) == mustang && reason == "ok-heap", "16-character car name is read from the heap");
    Check(Read(Heap(broken), reason).empty(), "invalid characters are rejected");

    GameString bad = Heap(mustang);
    bad.heap = reinterpret_cast<const char*>(0x10008ull);
    Check(Read(bad, reason).empty() && reason == "heap-unreadable", "unreadable heap text is rejected");
    bad = Heap(mustang);
    bad.length = 12;
    Check(Read(bad, reason).empty(), "text longer than its length is rejected");
    Check(Read(GameString{}, reason).empty() && reason == "not-a-string", "empty field is not a string");
}

void TestHudCodeCheck()
{
    auto* image = static_cast<std::uint8_t*>(
        VirtualAlloc(nullptr, kExpectedImageSize, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE));
    if (image == nullptr)
    {
        Check(false, "allocate synthetic image");
        return;
    }
    const auto base = reinterpret_cast<std::uintptr_t>(image);
    std::uint8_t* site = image + kHudInstructionRva;

    Check(!HudCodeAsExpected(base), "unknown code turns the hook off");
    std::memcpy(site, kHudInstructionBytes.data(), kHudInstructionBytes.size());
    Check(HudCodeAsExpected(base), "original code is accepted");

    const auto jumpTo = [&](const std::int32_t relative)
    {
        site[0] = 0xE9;
        std::memcpy(site + 1, &relative, sizeof(relative));
    };
    jumpTo(0x10000000);
    Check(HudCodeAsExpected(base), "another mod's jump out of the image is accepted");
    jumpTo(0x100);
    Check(!HudCodeAsExpected(base), "a jump inside the image is refused");
    jumpTo(0x10000000);
    site[kHudInstructionSize] ^= 0xFF;
    Check(!HudCodeAsExpected(base), "changed code after the jump is refused");
    VirtualFree(image, 0, MEM_RELEASE);
}

void TestSwitch()
{
    wchar_t temp[MAX_PATH]{};
    GetTempPathW(MAX_PATH, temp);
    const std::wstring folder = std::wstring(temp) + L"AzimuthRPC-test-" + std::to_wstring(GetCurrentProcessId());
    CreateDirectoryW(folder.c_str(), nullptr);

    int handle = 0;
    FH2ModApi api{};
    api.size = sizeof(api);
    api.api_version = FH2MOD_API_VERSION;
    api.azimuth_dir = folder.c_str();
    api.add_setting = [](FH2Mod*, const FH2Setting* row) -> int
    {
        g_rowValue = row->value;
        g_rowChanged = row->on_change;
        return 1;
    };
    api.enable_hooks = [](FH2Mod*, FH2Hook*) -> int { return ++g_enableCalls; };
    api.disable_hooks = [](FH2Mod*, FH2Hook*) -> int { return ++g_disableCalls; };
    g_platformApi = &api;
    g_registeredMod = reinterpret_cast<FH2Mod*>(&handle);
    g_hudHook = reinterpret_cast<FH2Hook*>(&handle);

    AddSettings();
    Check(g_rowValue == 1 && g_rowChanged != nullptr, "Rich Presence is on by default");
    if (g_rowChanged != nullptr)
        g_rowChanged(nullptr, kEnabledKey, 0);
    Check(!g_enabled.load(), "the in-game row switches it off");
    ApplyEnabled(false);
    Check(g_disableCalls == 1, "switching off disables the hook");
    g_enabled.store(true);
    AddSettings();
    Check(g_rowValue == 0 && !g_enabled.load(), "the choice is kept for the next start");
    ApplyEnabled(true);
    Check(g_enableCalls == 1, "switching on enables the hook");
    AddSettings();
    Check(g_rowValue == 1, "switching on is kept too");

    g_platformApi = nullptr;
    g_registeredMod = nullptr;
    DeleteFileW((folder + L"\\AzimuthRPC\\AzimuthRPC.ini").c_str());
    RemoveDirectoryW((folder + L"\\AzimuthRPC").c_str());
    RemoveDirectoryW(folder.c_str());
}
} // namespace

int main()
{
    // Keep the test's lines out of the player's real log.
    wchar_t temp[MAX_PATH]{};
    GetTempPathW(MAX_PATH, temp);
    SetEnvironmentVariableW(L"LOCALAPPDATA", temp);

    TestCarStrings();
    TestHudCodeCheck();
    TestSwitch();
    std::printf("%d native failure(s)\n", g_failures);
    return g_failures == 0 ? EXIT_SUCCESS : EXIT_FAILURE;
}
