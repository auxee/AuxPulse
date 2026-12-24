using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AuxPulse.Data;

namespace AuxPulse.Core.Remote;

public enum RemoteMessageType
{
    Host,
    Join,
    JoinPending,
    Approved,
    Denied,
    Control,
    Status,
    End,
    Safeword,
    Ping,
    Pong,
    Error,
}

public sealed class ControlBody
{
    public double Level { get; set; }
    public PatternKind? Pattern { get; set; }
    public bool HoldMax { get; set; }
    public bool Takeover { get; set; }
    public bool Paused { get; set; }
    public bool? Pad { get; set; }
    public double? PadX { get; set; }
    public bool? PadDown { get; set; }
}

public sealed class StatusBody
{
    public double AppliedLevel { get; set; }
    public double Cap { get; set; }
    public bool HostPaused { get; set; }
    public bool Panic { get; set; }
    public bool TakeoverAllowed { get; set; }
    public bool TakeoverActive { get; set; }
    public long ExpiresAtMs { get; set; }
    public int ToyCount { get; set; }
}

public sealed class RemoteEnvelope
{
    public int V { get; set; } = RemoteCodec.ProtocolVersion;
    public RemoteMessageType Type { get; set; }
    public string Session { get; set; } = string.Empty;
    public long Seq { get; set; }
    public long SentAtMs { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string? Reason { get; set; }
    public ControlBody? Control { get; set; }
    public StatusBody? Status { get; set; }
}

public static class RemoteCodec
{
    public const int ProtocolVersion = 1;
    public const int MaxMessageBytes = 4096;
    public const int MaxNameLength = 32;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) },
        MaxDepth = 8,
    };

    public static long ToUnixMs(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    public static DateTime FromUnixMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

    public static string Serialize(RemoteEnvelope envelope)
    {
        return JsonSerializer.Serialize(envelope, Options);
    }

    public static RemoteEnvelope? Deserialize(string json)
    {
        if (string.IsNullOrEmpty(json) || System.Text.Encoding.UTF8.GetByteCount(json) > MaxMessageBytes)
        {
            return null;
        }

        try
        {
            var envelope = JsonSerializer.Deserialize<RemoteEnvelope>(json, Options);
            if (envelope is null || envelope.V != ProtocolVersion || !Enum.IsDefined(envelope.Type))
            {
                return null;
            }

            if (envelope.Name is { Length: > MaxNameLength })
            {
                envelope.Name = envelope.Name[..MaxNameLength];
            }

            if (envelope.Control is { } control)
            {
                control.Level = Levels.Clamp01(control.Level);
                if (control.PadX is { } padX)
                {
                    control.PadX = Levels.Clamp01(padX);
                }
                if (control.Pattern is { } pattern && !Enum.IsDefined(pattern))
                {
                    control.Pattern = null;
                }
            }

            return envelope;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public static class PairingCode
{
    public const int Length = 6;
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string Generate()
    {
        Span<char> chars = stackalloc char[Length];
        for (var i = 0; i < Length; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }

        return new string(chars);
    }

    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        return new string(input.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
    }

    public static bool IsWellFormed(string? input)
    {
        var code = Normalize(input);
        return code.Length == Length && code.All(c => Alphabet.Contains(c));
    }

    public static string NewSessionId()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    }
}

public static class RemotePatterns
{
    public static int PeriodFor(PatternKind kind)
    {
        return kind switch
        {
            PatternKind.Pulse => 800,
            PatternKind.Wave => 2000,
            PatternKind.Escalate => 6000,
            PatternKind.Tease => 5000,
            PatternKind.Heartbeat => 1100,
            _ => 1000,
        };
    }
}
