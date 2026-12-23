namespace Plappy.Library;

internal enum BodySize
{
    Small,
    Standard,
    Tall,
    Big,
}

/// <summary>
/// The playable bodies by model race, with the size class partner mods are made for, and who may take part. No game access: the offline
/// tests compile this file.
/// </summary>
internal sealed record Race(string Code, bool Female, BodySize Size, string[] Words)
{
    public static readonly IReadOnlyList<Race> All =
    [
        new("c0101", false, BodySize.Standard, ["mid", "midlander", "hyur"]),
        new("c0201", true, BodySize.Standard, ["mid", "midlander", "hyur"]),
        new("c0301", false, BodySize.Standard, ["high", "highlander", "hyur"]),
        new("c0401", true, BodySize.Standard, ["high", "highlander", "hyur"]),
        new("c0501", false, BodySize.Tall, ["elezen", "ele", "elf"]),
        new("c0601", true, BodySize.Tall, ["elezen", "ele", "elf"]),
        new("c0701", false, BodySize.Standard, ["miqo", "miq", "miqote", "cat"]),
        new("c0801", true, BodySize.Standard, ["miqo", "miq", "miqote", "cat"]),
        new("c0901", false, BodySize.Big, ["roe", "roegadyn"]),
        new("c1001", true, BodySize.Tall, ["roe", "roegadyn"]),
        new("c1301", false, BodySize.Standard, ["aura", "au", "ra", "raen", "xaela"]),
        new("c1401", true, BodySize.Standard, ["aura", "au", "ra", "raen", "xaela"]),
        new("c1501", false, BodySize.Big, ["hroth", "hrothgar"]),
        new("c1601", true, BodySize.Tall, ["hroth", "hrothgar"]),
        new("c1701", false, BodySize.Standard, ["viera", "bun"]),
        new("c1801", true, BodySize.Standard, ["viera", "bun"]),
    ];

    /// <summary>The body with this code (c0801), or null for one Plappy doesn't play on.</summary>
    public static Race? Of(string code) => All.FirstOrDefault(race => race.Code == code);

    public static Race? Of(ushort raceSexId) => Of($"c{raceSexId:D4}");

    /// <summary>
    /// Whether a human's body is an adult's, the rule Instant Pose keeps for Slappy's pairs: an adult model of a known race other than
    /// Lalafell, with the body type Normal or Old. Anything else, unknown values included, isn't.
    /// </summary>
    public static bool Adult(ushort raceSexId, byte race, byte bodyType) =>
        raceSexId % 100 == 1 && raceSexId / 100 is (>= 1 and <= 10) or (>= 13 and <= 18) && race is 1 or 2 or (>= 4 and <= 8) && bodyType is 1 or 3;
}
