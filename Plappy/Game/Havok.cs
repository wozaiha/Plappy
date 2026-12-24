// Havok loading and sampling adapted from Universal Mod Converter and Instant Edit, which adapted them from VFXEditor (GPL-3.0).
// See THIRD-PARTY-NOTICES.md.
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FFXIVClientStructs.Havok.Animation;
using FFXIVClientStructs.Havok.Animation.Animation;
using FFXIVClientStructs.Havok.Animation.Playback;
using FFXIVClientStructs.Havok.Animation.Playback.Control;
using FFXIVClientStructs.Havok.Animation.Rig;
using FFXIVClientStructs.Havok.Common.Base.Container.Array;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using FFXIVClientStructs.Havok.Common.Base.Object;
using FFXIVClientStructs.Havok.Common.Base.Types;
using FFXIVClientStructs.Havok.Common.Serialize.Resource;
using FFXIVClientStructs.Havok.Common.Serialize.Util;
using Plappy.Sync;

namespace Plappy.Game;

/// <summary>One clip of a PAP, as far as playing it safely needs: how long it is, and the highest bone and float slot it moves.</summary>
internal readonly record struct ClipFacts(float Duration, int Bones, int Floats);

/// <summary>
/// The game's own Havok, used to read animation and skeleton files. A damaged file throws <see cref="InvalidDataException"/>. Framework thread
/// only: it is the game's memory.
/// </summary>
internal static unsafe class Havok
{
    private const int MaxTracks = 4096;
    // Degrees a clip turns a shaft bone from its rest at least, when it poses the shaft at all.
    private const float PosedFrom = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Quantized
    {
        public hkaAnimation Animation;
        public hkArray<byte> Data;
        public uint Endian;
        public uint Padding;
        public hkaSkeleton* Skeleton;
    }

    // hkaPredictiveCompressedAnimation (Havok 2013, x64).
    [StructLayout(LayoutKind.Explicit, Size = 0xC0)]
    private struct Predictive
    {
        [FieldOffset(0x00)] public hkaAnimation Animation;
        [FieldOffset(0x9C)] public int NumBones;
        [FieldOffset(0xA0)] public int NumFloatSlots;
        [FieldOffset(0xB0)] public hkaSkeleton* Skeleton;
    }

    /// <summary>The race a PAP was made on, from its header (801 for c0801).</summary>
    public static ushort PapRace(byte[] pap)
    {
        PapHavok(pap);
        return BinaryPrimitives.ReadUInt16LittleEndian(pap.AsSpan(10));
    }

    /// <summary>What tells a PAP's motion from another's, whatever emote and body it is for: the rest of the file names those.</summary>
    public static string Motion(byte[] pap) => Convert.ToHexString(SHA1.HashData(PapHavok(pap)));

    /// <summary>What every clip of a PAP moves.</summary>
    public static List<ClipFacts> Facts(byte[] pap)
    {
        using var document = new Document(PapHavok(pap));
        var facts = new List<ClipFacts>();
        for (var i = 0; i < document.Container->Bindings.Length; i++)
        {
            var binding = document.Container->Bindings[i].ptr;
            Check(binding);
            var animation = binding->Animation.ptr;
            facts.Add(new ClipFacts(animation->Duration, Reach(binding->TransformTrackToBoneIndices, animation->NumberOfTransformTracks),
                Reach(binding->FloatTrackToFloatSlotIndices, animation->NumberOfFloatTracks)));
        }
        return facts;
    }

    /// <summary>
    /// The first clip of <paramref name="pap"/> sampled into a stick figure on the skeleton of <paramref name="sklb"/>. Skeleton mods only add
    /// bones after the game's, so a clip made for more or fewer of them is sampled on that many: the figure needs none of the added ones.
    /// </summary>
    public static WireClip Sample(byte[] pap, byte[] sklb)
    {
        using var clip = new Document(PapHavok(pap));
        using var rig = new Document(SklbHavok(sklb));
        if (clip.Container->Bindings.Length < 1 || rig.Container->Skeletons.Length < 1)
            throw new InvalidDataException("The file has no animation or no skeleton.");
        var binding = clip.Container->Bindings[0].ptr;
        var whole = rig.Container->Skeletons[0].ptr;
        Check(binding);
        Check(whole);
        var animation = binding->Animation.ptr;

        using var arena = new Arena();
        var skeleton = arena.Alloc<hkaSkeleton>();
        *skeleton = *whole;
        skeleton->MemSizeAndRefCount = 0;
        var (reach, floatReach) = (Reach(binding->TransformTrackToBoneIndices, animation->NumberOfTransformTracks), Reach(binding->FloatTrackToFloatSlotIndices, animation->NumberOfFloatTracks));
        var (bones, floats) = Made(animation) ?? (Math.Max(whole->Bones.Length, reach), Math.Max(whole->FloatSlots.Length, floatReach));
        if (bones is < 1 or > MaxTracks || floats is < 0 or > MaxTracks || reach > bones || floatReach > floats)
            throw new InvalidDataException("The animation is damaged.");
        Resize(ref skeleton->Bones, bones, default, arena);
        Resize(ref skeleton->ParentIndices, bones, (short)0, arena);
        Resize(ref skeleton->ReferencePose, bones, new hkQsTransformf { Rotation = new() { W = 1 }, Scale = new() { X = 1, Y = 1, Z = 1, W = 1 } }, arena);
        Resize(ref skeleton->FloatSlots, floats, default, arena);
        Resize(ref skeleton->ReferenceFloats, floats, 0f, arena);

        var joints = new int[WireClip.Joints.Length];
        Array.Fill(joints, -1);
        for (var i = 0; i < Math.Min(bones, whole->Bones.Length); i++)
            if (Array.IndexOf(WireClip.Joints, skeleton->Bones[i].Name.String) is >= 0 and var joint)
                joints[joint] = i;
        if (joints.Contains(-1))
            throw new InvalidDataException("The skeleton lacks a body bone.");
        var marked = new int[ClipMarks.Bones.Length];
        Array.Fill(marked, -1);
        for (var i = 0; i < Math.Min(bones, whole->Bones.Length); i++)
            if (Array.IndexOf(ClipMarks.Bones, skeleton->Bones[i].Name.String) is >= 0 and var bone)
                marked[bone] = i;

        var frames = !(animation->Duration > .01f) ? 1 : Math.Clamp((int)MathF.Ceiling(animation->Duration * 12), 8, WireClip.MaxFrames);
        var sampled = new Vector3[frames][];
        var seen = new (Vector3 At, Quaternion Turn)?[frames][];
        var posed = false;
        using var sampler = new Sampler(skeleton, binding, arena);
        var places = new (Vector3 At, Quaternion Turn, Vector3 Scale)[bones];
        for (var frame = 0; frame < frames; frame++)
        {
            sampler.Sample(animation->Duration * frame / frames);
            for (var i = 0; i < bones; i++)
            {
                var local = sampler.Transforms[i];
                var at = new Vector3(local.Translation.X, local.Translation.Y, local.Translation.Z);
                var turn = Quaternion.Normalize(new Quaternion(local.Rotation.X, local.Rotation.Y, local.Rotation.Z, local.Rotation.W));
                var parent = skeleton->ParentIndices[i];
                // Parents come before their children in a Havok skeleton.
                if (parent >= 0 && parent < i)
                {
                    at = places[parent].At + Vector3.Transform(at * places[parent].Scale, places[parent].Turn);
                    turn = places[parent].Turn * turn;
                }
                places[i] = (at, turn, new Vector3(local.Scale.X, local.Scale.Y, local.Scale.Z));
            }
            sampled[frame] = [.. joints.Select(joint => places[joint].At)];
            if (sampled[frame].Any(at => !float.IsFinite(at.X + at.Y + at.Z) || at.Length() > 50))
                throw new InvalidDataException("The animation has no readable pose.");
            seen[frame] = [.. marked.Select(bone => bone < 0 ? ((Vector3, Quaternion)?)null : (places[bone].At, places[bone].Turn))];
            for (var i = 0; i < ClipMarks.Shaft.Length; i++)
                posed |= marked[i] >= 0 && Off(sampler.Transforms[marked[i]], skeleton->ReferencePose[marked[i]]) >= PosedFrom;
        }
        return new WireClip { Duration = animation->Duration, Race = PapRace(pap), Posed = posed, Rigged = marked[0] >= 0, Frames = sampled, Marks = [.. seen.Select(frame => ClipMarks.From(frame, posed))] };

        // Degrees between two turns.
        static float Off(hkQsTransformf a, hkQsTransformf b) => 2 * MathF.Acos(Math.Clamp(Math.Abs(Quaternion.Dot(Turn(a), Turn(b))), 0, 1)) * 180 / MathF.PI;

        static Quaternion Turn(hkQsTransformf of) => Quaternion.Normalize(new Quaternion(of.Rotation.X, of.Rotation.Y, of.Rotation.Z, of.Rotation.W));
    }

    /// <summary>Makes a skeleton copy's list shorter, or longer on memory of our own with <paramref name="more"/> at its end.</summary>
    private static void Resize<T>(ref hkArray<T> list, int count, T more, Arena arena) where T : unmanaged
    {
        if (count > list.Length)
        {
            var longer = arena.Alloc<T>(count);
            for (var i = 0; i < count; i++)
                longer[i] = i < list.Length ? list.Data[i] : more;
            list.Data = longer;
            // Lightless checks the capacity too. The top bit: not Havok's memory to free.
            list.CapacityAndFlags = count | int.MinValue;
        }
        list.Length = count;
    }

    /// <summary>The Havok part of a PAP, after its header's checks.</summary>
    private static byte[] PapHavok(byte[] data)
    {
        if (data.Length < 26 || data.Length > PairPacket.MaxFile || !data.AsSpan(0, 4).SequenceEqual("pap "u8) || BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != 0x00020001)
            throw new InvalidDataException("This isn't an animation file.");
        var count = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(8));
        var info = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(14));
        var havok = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(18));
        var timeline = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(22));
        if (count is < 1 or > 4096 || info < 26 || (long)info + count * 40 > havok || havok > timeline || timeline > data.Length)
            throw new InvalidDataException("The animation file is damaged.");
        return data[havok..timeline];
    }

    /// <summary>The Havok part of a skeleton file.</summary>
    private static byte[] SklbHavok(byte[] data)
    {
        if (data.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x736B6C62)
            throw new InvalidDataException("This isn't a skeleton file.");
        var offset = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6)) switch
        {
            0x3132 => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(10)),
            0x3133 => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12)),
            _ => 0,
        };
        if (offset <= 0 || offset >= data.Length)
            throw new InvalidDataException("The skeleton file is damaged.");
        return data[offset..];
    }

    /// <summary>The bones and float slots a squeezed clip was made for; null for one that fits any skeleton with its bones.</summary>
    private static (int Bones, int Floats)? Made(hkaAnimation* animation)
    {
        switch (animation->Type)
        {
            case hkaAnimation.AnimationType.PredictiveCompressedAnimation:
                var predictive = (Predictive*)animation;
                return (predictive->NumBones, predictive->NumFloatSlots);
            case hkaAnimation.AnimationType.QuantizedCompressedAnimation:
                var data = ((Quantized*)animation)->Data;
                if (data.Data == null || data.Length < 12)
                    throw new InvalidDataException("The animation's data is missing.");
                // The header: its size, then the bone and float counts.
                return (((ushort*)data.Data)[1], ((ushort*)data.Data)[2]);
            default:
                return null;
        }
    }

    /// <summary>One past the highest index a track lands on; without a map, track i lands on i.</summary>
    private static int Reach(hkArray<short> map, int tracks)
    {
        if (map.Length == 0)
            return tracks;
        var highest = -1;
        for (var i = 0; i < map.Length; i++)
            highest = Math.Max(highest, map[i]);
        return highest + 1;
    }

    private static void Check(hkaAnimationBinding* binding)
    {
        if (binding == null || binding->Animation.ptr == null || binding->Animation.ptr->NumberOfTransformTracks is < 0 or > MaxTracks ||
            binding->Animation.ptr->NumberOfFloatTracks is < 0 or > MaxTracks || !float.IsFinite(binding->Animation.ptr->Duration))
            throw new InvalidDataException("The animation is damaged.");
        Check(binding->TransformTrackToBoneIndices);
        Check(binding->FloatTrackToFloatSlotIndices);
    }

    private static void Check(hkaSkeleton* skeleton)
    {
        if (skeleton == null || skeleton->Bones.Length < 1 || skeleton->ParentIndices.Length != skeleton->Bones.Length || skeleton->ReferencePose.Length != skeleton->Bones.Length ||
            skeleton->ReferenceFloats.Length != skeleton->FloatSlots.Length)
            throw new InvalidDataException("The skeleton is damaged.");
        Check(skeleton->Bones);
        Check(skeleton->ParentIndices);
        Check(skeleton->ReferencePose);
    }

    private static void Check<T>(hkArray<T> array) where T : unmanaged
    {
        if (array.Length is < 0 or > MaxTracks || array.Length > 0 && array.Data == null)
            throw new InvalidDataException("The Havok data is damaged.");
    }

    /// <summary>A loaded Havok file. Havok may keep pointing into the bytes, so they stay pinned as long as it lives.</summary>
    private sealed class Document : IDisposable
    {
        private static ReadOnlySpan<byte> Tagfile => [0x1E, 0x0D, 0xB0, 0xCA, 0xCE, 0xFA, 0x11, 0xD0];
        private static ReadOnlySpan<byte> Packfile => [0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10];

        private hkResource* resource;
        private GCHandle input;

        public Document(byte[] bytes)
        {
            if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(Tagfile) && !bytes.AsSpan(0, 8).SequenceEqual(Packfile))
                throw new InvalidDataException("The file holds no Havok data.");
            var registry = hkBuiltinTypeRegistry.Instance();
            if (registry == null)
                throw new InvalidDataException("The game's Havok isn't available.");
            var options = new hkSerializeUtil.LoadOptions { TypeInfoRegistry = registry->GetTypeInfoRegistry(), ClassNameRegistry = registry->GetClassNameRegistry() };
            input = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                resource = hkSerializeUtil.LoadFromBuffer((byte*)input.AddrOfPinnedObject(), bytes.Length, null, &options);
                if (resource == null)
                    throw new InvalidDataException("Havok couldn't load the file.");
                var root = (hkRootLevelContainer*)resource->GetContentsPointer("hkRootLevelContainer", registry->GetTypeInfoRegistry());
                Container = root == null ? null : (hkaAnimationContainer*)root->findObjectByType("hkaAnimationContainer", null);
                if (Container == null)
                    throw new InvalidDataException("The file has no animations.");
                Check(Container->Bindings);
                Check(Container->Skeletons);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public hkaAnimationContainer* Container { get; private set; }

        public void Dispose()
        {
            if (resource != null)
                ((hkReferencedObject*)resource)->RemoveReference();
            resource = null;
            Container = null;
            if (input.IsAllocated)
                input.Free();
        }
    }

    /// <summary>Native memory of Plappy's own, freed together.</summary>
    private sealed class Arena : IDisposable
    {
        private readonly List<nint> blocks = [];

        public T* Alloc<T>(int count = 1) where T : unmanaged
        {
            var size = ((nuint)Math.Max(16, checked(count * sizeof(T))) + 15) & ~(nuint)15;
            var block = NativeMemory.AlignedAlloc(size, 16);
            NativeMemory.Clear(block, size);
            blocks.Add((nint)block);
            return (T*)block;
        }

        public void Dispose()
        {
            foreach (var block in blocks)
                NativeMemory.AlignedFree((void*)block);
            blocks.Clear();
        }
    }

    /// <summary>
    /// One clip played on one skeleton outside any actor. The binding is a copy with no memory size, so releasing the control never frees it.
    /// </summary>
    private sealed class Sampler : IDisposable
    {
        private readonly hkaSkeleton* skeleton;
        private readonly hkaAnimatedSkeleton* animated;
        private readonly hkaAnimationControl* control;
        private readonly float* floats;

        public Sampler(hkaSkeleton* skeleton, hkaAnimationBinding* source, Arena arena)
        {
            this.skeleton = skeleton;
            var binding = arena.Alloc<hkaAnimationBinding>();
            *binding = *source;
            binding->MemSizeAndRefCount = 0;
            Transforms = arena.Alloc<hkQsTransformf>(skeleton->Bones.Length);
            floats = arena.Alloc<float>(Math.Max(1, skeleton->FloatSlots.Length));
            animated = arena.Alloc<hkaAnimatedSkeleton>();
            animated->Ctor1(skeleton);
            control = arena.Alloc<hkaAnimationControl>();
            control->Ctor1(binding);
            control->Weight = 1;
            animated->addAnimationControl(control);
            // Sync plugins refuse clips they take for dangerous. The figure would stand in its rest pose.
            if (animated->AnimationControls.Length == 1)
                return;
            Dispose();
            throw new InvalidDataException("A sync plugin blocked the animation as unsafe.");
        }

        public hkQsTransformf* Transforms { get; }

        public void Sample(float time)
        {
            control->LocalTime = time;
            // A squeezed clip reads the skeleton through a pointer a loaded file doesn't set: lent for this call only.
            var animation = control->Binding.ptr->Animation.ptr;
            var slot = animation->Type switch
            {
                hkaAnimation.AnimationType.PredictiveCompressedAnimation => &((Predictive*)animation)->Skeleton,
                hkaAnimation.AnimationType.QuantizedCompressedAnimation => &((Quantized*)animation)->Skeleton,
                _ => null,
            };
            var before = slot == null ? null : *slot;
            if (slot != null)
                *slot = skeleton;
            try { animated->sampleAndCombineAnimations(Transforms, floats); }
            finally
            {
                if (slot != null)
                    *slot = before;
            }
        }

        public void Dispose()
        {
            if (animated->AnimationControls.Length > 0)
                animated->removeAnimationControl(control);
            animated->Dtor();
            control->VirtDtor(0);
        }
    }
}
