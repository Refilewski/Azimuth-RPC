using System.Buffers.Binary;
using System.Numerics;
using System.Text;
namespace AzimuthRPC;

public sealed class GameSnapshotReader
{
    private readonly IMemoryReader memory;
    private readonly ILocationResolver _locationResolver;
    private string? _lastCarId;
    private string? _displayName;

    public GameSnapshotReader(IMemoryReader memory, ILocationResolver? locationResolver = null)
    {
        this.memory = memory;
        _locationResolver = locationResolver ?? new UnknownLocationResolver();
    }

    public GameSnapshot Capture(ulong gameBase, bool supportedBuild)
    {
        if (!supportedBuild) return GameSnapshot.Unavailable("Unsupported FH2 PE identity");
        if (!MemoryRead.Pointer(gameBase)) return GameSnapshot.Unavailable("Invalid game base");
        var frame = new PointerSnapshot(memory);
        var audioBytes = frame.Read(checked(gameBase + UiModeReader.AudioEngineRva), 8);
        var playerBytes = frame.Read(checked(gameBase + UiModeReader.PlayerManagerRva), 8);
        ulong audio = audioBytes is null ? 0 : BinaryPrimitives.ReadUInt64LittleEndian(audioBytes);
        ulong player = playerBytes is null ? 0 : BinaryPrimitives.ReadUInt64LittleEndian(playerBytes);
        if (!MemoryRead.Pointer(audio) || !MemoryRead.Pointer(player)) return GameSnapshot.Unavailable("Root pointers unavailable");
        var raw = frame.Read(audio, 0x2C0);
        if (raw is null) return GameSnapshot.Unavailable("Audio/vehicle snapshot read failed");
        var ui = UiModeReader.ReadSnapshot(gameBase, true, frame.Read);
        string? car = ReadHeapCar(raw.AsSpan(0x278, 32), audio + 0x278, frame, out string? heapStatus);
        string carProbeStatus = heapStatus ?? "";
        if (heapStatus is null) car = ReadCar(raw.AsSpan(0x278, 64), out carProbeStatus);
        if (car is null && heapStatus is null)
        {
            // Bounded recovery within the same validated AudioEngine object.
            // Keep the confirmed field as the primary source.
            var extended = frame.Read(audio, 0x600);
            if (extended is not null && TryFindFallbackCar(extended, out var recovered, out int recoveredAt))
            {
                car = recovered;
                carProbeStatus = $"fallback@0x{recoveredAt:X}";
            }
        }
        if (car != _lastCarId) { _lastCarId = car; _displayName = FriendlyCarName(car); }
        float mph = F32(raw, 0x90);
        float? speed = float.IsFinite(mph) && mph >= 0 && mph <= 400 ? mph : null;
        var position = Vector(raw, 0xA0, 100000);
        var mirror = Vector(raw, 0x190, 100000);
        bool mirrors = position.HasValue && mirror.HasValue && MathF.Abs(position.Value.X - mirror.Value.X) <= 1.5f && MathF.Abs(position.Value.Y - mirror.Value.Y) <= 1.5f && MathF.Abs(position.Value.Z - mirror.Value.Z) <= 1.5f;
        var vehicle = new VehicleState(speed, position, Vector(raw, 0x170, 500), mirrors);
        var registryBytes = frame.Read(audio + UiModeReader.RegistryPointerOffset, 8);
        ulong registry = registryBytes is null ? 0 : BinaryPrimitives.ReadUInt64LittleEndian(registryBytes);
        if (!frame.Validate()) return GameSnapshot.Unavailable("Pointer chain changed while reading");
        string? location = position is Vector3 p ? _locationResolver.Resolve(p) : null;
        return new GameSnapshot
        {
            Attached = true,
            GameBase = gameBase,
            Roots = new(player, audio, registry),
            Car = new(car, _displayName),
            CarProbeStatus = carProbeStatus,
            Vehicle = vehicle,
            UiMode = ui.Mode,
            Raw = new(ui.Frontend.Valid, ui.Frontend.HubFamily, ui.Flow.Valid, ui.Flow.Primary, ui.Flow.Secondary, ui.GameManager.Valid, ui.GameManager.Loading, ui.GameManager.LoadA, ui.GameManager.LoadB),
            WorldPresence = VehiclePresence(ui.Mode, car, vehicle),
            Location = location
        };
    }
    private static WorldPresence VehiclePresence(UiMode mode, string? car, VehicleState v)
    {
        // Preserved current-source fallback, not a confirmed gameplay detector.
        if (mode != UiMode.Unknown || string.IsNullOrWhiteSpace(car) || v.Position is null || !v.PositionMirrorsMatch || v.SpeedKmh is not float speed || v.VelocityKmh is not float velocity) return WorldPresence.Unknown;
        return speed <= 3 && velocity <= 5 || MathF.Abs(speed - velocity) <= MathF.Max(10, speed * .15f) ? WorldPresence.InWorld : WorldPresence.Unknown;
    }
    private static float F32(byte[] data, int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));
    private static Vector3? Vector(byte[] data, int offset, float bound)
    {
        float x = F32(data, offset), y = F32(data, offset + 4), z = F32(data, offset + 8);
        return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) && MathF.Abs(x) <= bound && MathF.Abs(y) <= bound && MathF.Abs(z) <= bound ? new Vector3(x, y, z) : null;
    }
    // The field is a 32-byte string object: 16 bytes of text or a heap pointer,
    // then 64-bit length and capacity. IDs of 16 characters or more are on the
    // heap. status is null when the field does not hold a heap string.
    private static string? ReadHeapCar(ReadOnlySpan<byte> field, ulong fieldAddress, PointerSnapshot frame, out string? status)
    {
        status = null;
        ulong length = BinaryPrimitives.ReadUInt64LittleEndian(field[16..]);
        ulong capacity = BinaryPrimitives.ReadUInt64LittleEndian(field[24..]);
        if (capacity is < 16 or > 4096 || length is < 5 or > 63 || capacity < length) return null;

        ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(field);
        if (!MemoryRead.Pointer(pointer)) { status = "heap-invalid-pointer"; return null; }

        // Padded to a fixed 64 bytes so the inline parser applies the same rules.
        byte[]? text = frame.Read(pointer, (int)length + 1);
        byte[]? again = frame.Read(pointer, (int)length + 1);
        byte[]? fieldAgain = frame.Read(fieldAddress, 32);
        if (text is null || again is null || fieldAgain is null) { status = "heap-unreadable"; return null; }
        if (!text.AsSpan().SequenceEqual(again) || !field.SequenceEqual(fieldAgain)) { status = "heap-changed"; return null; }

        Span<byte> padded = stackalloc byte[64];
        padded.Clear();
        text.CopyTo(padded);
        string? car = ReadCar(padded, out string inner);
        if (car is null || car.Length != (int)length) { status = "heap-" + (car is null ? inner : "length-mismatch"); return null; }
        status = "ok-heap";
        return car;
    }
    private static string? ReadCar(ReadOnlySpan<byte> bytes, out string status)
    {
        int end = bytes.IndexOf((byte)0);
        if (end < 0 || end > 63)
        {
            status = "unterminated";
            return null;
        }
        if (end == 0)
        {
            status = "empty";
            return null;
        }
        if (end < 5)
        {
            status = "too-short";
            return null;
        }
        for (int i = 0; i < end; i++)
        {
            byte b = bytes[i];
            if (!((b >= 'A' && b <= 'Z') ||
                  (b >= 'a' && b <= 'z') ||
                  (b >= '0' && b <= '9') || b == '_'))
            {
                status = "invalid-character";
                return null;
            }
        }

        string value = Encoding.ASCII.GetString(bytes[..end]);
        if (!value.Contains('_'))
        {
            status = "missing-underscore";
            return null;
        }
        status = "ok";
        return value;
    }

    private static bool TryFindFallbackCar(ReadOnlySpan<byte> raw, out string? car, out int offset)
    {
        car = null;
        offset = 0;
        for (int at = 0x200; at <= 0x500; at++)
        {
            if (raw[at - 1] != 0)
                continue;
            string? candidate = ReadCar(raw.Slice(at, 64), out _);
            if (candidate is null || !LooksLikeFallbackCarId(candidate))
                continue;
            if (car is not null && car != candidate)
            {
                car = null;
                return false;
            }
            if (car is null)
            {
                car = candidate;
                offset = at;
            }
        }
        return car is not null;
    }

    private static bool LooksLikeFallbackCarId(string id)
    {
        int first = id.IndexOf('_'), last = id.LastIndexOf('_');
        if (first < 2 || first > 5 || last <= first + 1)
            return false;
        for (int i = 0; i < first; i++)
            if (id[i] < 'A' || id[i] > 'Z')
                return false;
        int yearLength = id.Length - last - 1;
        if (yearLength != 2 && yearLength != 4)
            return false;
        for (int i = last + 1; i < id.Length; i++)
            if (id[i] < '0' || id[i] > '9')
                return false;
        return true;
    }

    private static string? FriendlyCarName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        // Confirmed from live FH2 dumps.
        if (raw.Equals("LAM_Huracan_15", StringComparison.OrdinalIgnoreCase))
            return "Lamborghini Huracan LP 610-4";
        if (raw.Equals("TOY_SupraRZ_98", StringComparison.OrdinalIgnoreCase))
            return "Toyota Supra RZ";

        string[] parts = raw.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return raw;

        var brands = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["LAM"] = "Lamborghini",
            ["FER"] = "Ferrari",
            ["FOR"] = "Ford",
            ["BMW"] = "BMW",
            ["AUD"] = "Audi",
            ["CHE"] = "Chevrolet",
            ["DOD"] = "Dodge",
            ["NIS"] = "Nissan",
            ["HON"] = "Honda",
            ["MAZ"] = "Mazda",
            ["MCL"] = "McLaren",
            ["MER"] = "Mercedes-Benz",
            ["POR"] = "Porsche",
            ["SUB"] = "Subaru",
            ["TOY"] = "Toyota",
            ["VOL"] = "Volvo",
            ["VW"] = "Volkswagen",
            ["AST"] = "Aston Martin",
            ["ALF"] = "Alfa Romeo",
            ["BUG"] = "Bugatti",
            ["JAG"] = "Jaguar",
            ["LOT"] = "Lotus",
            ["MAS"] = "Maserati",
            ["RUF"] = "RUF",
            ["TES"] = "Tesla",
            ["LEX"] = "Lexus",
            ["MITS"] = "Mitsubishi",
            ["PEU"] = "Peugeot",
            ["REN"] = "Renault",
            ["MIN"] = "MINI",
        };

        string brand = brands.TryGetValue(parts[0], out string? b) ? b : parts[0];
        string model = string.Join(' ', parts.Skip(1).Where(x => !(x.Length == 2 && int.TryParse(x, out _))));
        model = model.Replace('-', ' ');
        return string.IsNullOrWhiteSpace(model) ? brand : $"{brand} {model}";
    }

}
