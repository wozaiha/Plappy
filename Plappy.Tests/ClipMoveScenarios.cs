using System.Buffers.Binary;
using System.Text;
using Plappy.Library;
using static Plappy.Tests.Support;

namespace Plappy.Tests;

/// <summary>A clip moved to another timeline, over made-up files with the parts that name it.</summary>
internal static class ClipMoveScenarios
{
    private const string Ground = "cbem_j_pose01_2lp";
    private static readonly byte[] Motion = [1, 2, 3, 4, 5, 6, 7];

    public static void Renames()
    {
        foreach (var name in (string[])["cbem_s_pose01_2lp", "cbem_sp04", "cbem_emot_with_a_longer_name1"])
        {
            var moved = ClipMove.To(Pap(name), Ground)!;
            Same(Ground, ClipMove.Name(moved), $"{name} has the new name");
            Same($"{Ground},cfxf_smile | {Ground}", Played(moved), $"{name}: its timeline plays the new one, and the face it had");
            Check(moved.AsSpan(66, Motion.Length).SequenceEqual(Motion), $"{name}: the motion stays");
        }
        var same = Pap(Ground);
        Check(ReferenceEquals(same, ClipMove.To(same, Ground)), "nothing to do for one that has the name");
    }

    public static void Several()
    {
        var pack = Pap("cbna_add_dmg_f", "cbem_sp04", "cbep_e_joy");
        Same("cbem_sp04", ClipMove.Name(pack), "the clip that moves the whole body");
        Same($"cbna_add_dmg_f,cfxf_smile | {Ground},cfxf_smile | cbep_e_joy,cfxf_smile | cbna_add_dmg_f {Ground} cbep_e_joy", Played(ClipMove.To(pack, Ground)!), "the others keep their names");
        Check(ClipMove.To(Pap("cbep_e_joy"), Ground) == null, "an upper body clip can't be a pose");
        Throws(() => ClipMove.To(Pap("cbem_sp04", Ground), Ground), "two clips of one name");
    }

    public static void Damaged()
    {
        var sound = Pap("cbem_sp04");
        Throws(() => ClipMove.To([], Ground), "an empty file");
        Throws(() => ClipMove.To(sound[..^30], Ground), "a file cut short");
        Throws(() => ClipMove.To(sound, "cbem_j_pose01_2lp_that_is_much_too_long"), "a name that doesn't fit");
        for (var at = 0; at < sound.Length; at++)
        {
            var broken = (byte[])sound.Clone();
            broken[at] ^= 0xFF;
            try { ClipMove.To(broken, Ground); }
            catch (InvalidDataException) { }
            catch (Exception e) { Check(false, $"byte {at} changed: {e.GetType().Name}"); }
        }
    }

    private static void Throws(Action action, string name)
    {
        try { action(); }
        catch (InvalidDataException) { Check(true, name); return; }
        Check(false, $"{name}: no complaint");
    }

    private static byte[] Pap(params string[] clips)
    {
        var havok = 26 + clips.Length * 40;
        var timelines = havok + Motion.Length;
        var file = new MemoryStream();
        file.Write("pap "u8);
        file.Write(Bytes(0x00020001));
        file.Write([(byte)clips.Length, 0, 101, 0, 0, 0]);
        foreach (var offset in (int[])[26, havok, timelines])
            file.Write(Bytes(offset));
        foreach (var clip in clips)
        {
            var entry = new byte[40];
            Encoding.ASCII.GetBytes(clip, entry);
            file.Write(entry);
        }
        file.Write(Motion);
        for (var i = 0; i < clips.Length; i++)
        {
            file.Write(Timeline(clips[i]));
            if (i + 1 < clips.Length)
                file.Write(new byte[(int)((timelines - file.Length) & 3)]);
        }
        return file.ToArray();
    }

    /// <summary>One that plays the clip and a face over it.</summary>
    private static byte[] Timeline(string clip)
    {
        var (body, face) = (new byte[24], new byte[40]);
        "C009"u8.CopyTo(body);
        Bytes(body.Length).CopyTo(body, 4);
        "C010"u8.CopyTo(face);
        Bytes(face.Length).CopyTo(face, 4);
        // Counted from eight bytes into the entry to the texts after both.
        Bytes(body.Length + face.Length - 8).CopyTo(body, 20);
        Bytes(face.Length - 8 + clip.Length + 1).CopyTo(face, 32);
        var texts = Encoding.ASCII.GetBytes(clip + "\0cfxf_smile\0");
        return [.. "TMLB"u8, .. Bytes(12 + body.Length + face.Length + texts.Length), .. Bytes(2), .. body, .. face, .. texts];
    }

    /// <summary>What each timeline plays, then the clips' names; read on its own, the way the game goes about it.</summary>
    private static string Played(byte[] pap)
    {
        var count = BinaryPrimitives.ReadInt16LittleEndian(pap.AsSpan(8));
        var (first, parts) = (Int(pap, 22), new List<string>());
        var at = first;
        for (var i = 0; i < count; i++)
        {
            at += (first - at) & 3;
            Check(pap.AsSpan(at, 4).SequenceEqual("TMLB"u8), "every timeline is where the game looks");
            var face = at + 12 + 24;
            parts.Add($"{Text(pap, at + 20 + Int(pap, at + 32))},{Text(pap, face + 8 + Int(pap, face + 32))}");
            at += Int(pap, at + 4);
        }
        Same(pap.Length, at, "nothing after the last timeline");
        parts.Add(string.Join(' ', Enumerable.Range(0, count).Select(i => Text(pap, 26 + i * 40))));
        return string.Join(" | ", parts);
    }

    private static string Text(byte[] bytes, int at) => Encoding.ASCII.GetString(bytes, at, Array.IndexOf(bytes, (byte)0, at) - at);

    private static int Int(byte[] bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));

    private static byte[] Bytes(int value) => BitConverter.GetBytes(value);
}
