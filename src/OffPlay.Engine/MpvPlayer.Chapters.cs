using System.Runtime.InteropServices;
using OffPlay.Core.Media;

namespace OffPlay.Engine;

/// <summary>mpv_node per the VENDORED client.h: the 8-byte union comes FIRST
/// (offset 0) and the format int follows at offset 8 — reversed vs. upstream.
/// 16 bytes on x64 either way.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MpvNode
{
    public IntPtr U; // union: char* / int64 / double bits / mpv_node_list*
    public int Format;
}

/// <summary>mpv_node_list (client.h): count + parallel values/keys arrays.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MpvNodeList
{
    public int Num;
    public IntPtr Values;
    public IntPtr Keys;
}

public sealed partial class MpvPlayer
{
    private const int NodeSize = 16; // sizeof(mpv_node) on x64

    /// <summary>Chapters of the current file (tier-1 skip markers), refreshed at each FileLoaded.</summary>
    public IReadOnlyList<ChapterInfo> Chapters { get; private set; } = [];

    private void LoadChapters()
    {
        try
        {
            Chapters = ReadChapterList();
        }
        catch
        {
            Chapters = []; // chapters are a bonus, never a failure
        }
    }

    private List<ChapterInfo> ReadChapterList()
    {
        IntPtr namePtr = Utf8Buffer.Alloc("chapter-list");
        IntPtr nodePtr = Marshal.AllocHGlobal(NodeSize);
        try
        {
            Marshal.WriteInt64(nodePtr, 0);
            Marshal.WriteInt64(nodePtr, 8, 0);

            int result = MpvNative.mpv_get_property(_ctx, namePtr, MpvNative.FormatNode, nodePtr);
            if (result < 0)
                return [];

            List<ChapterInfo> chapters = ParseChapterNode(nodePtr);
            MpvNative.mpv_free_node_contents(nodePtr);
            return chapters;
        }
        finally
        {
            Utf8Buffer.Free(namePtr);
            Marshal.FreeHGlobal(nodePtr);
        }
    }

    private static List<ChapterInfo> ParseChapterNode(IntPtr nodePtr)
    {
        var node = Marshal.PtrToStructure<MpvNode>(nodePtr);
        if (node.Format != MpvNative.NodeArray || node.U == IntPtr.Zero)
            return [];

        var list = Marshal.PtrToStructure<MpvNodeList>(node.U);
        var chapters = new List<ChapterInfo>();

        for (int i = 0; i < list.Num; i++)
        {
            var entry = Marshal.PtrToStructure<MpvNode>(list.Values + (i * NodeSize));
            if (entry.Format != MpvNative.NodeMap || entry.U == IntPtr.Zero)
                continue;

            var map = Marshal.PtrToStructure<MpvNodeList>(entry.U);
            string title = "";
            bool hasTime = false;
            double time = 0;

            for (int k = 0; k < map.Num; k++)
            {
                string? key = Utf8Buffer.Read(Marshal.ReadIntPtr(map.Keys + (k * IntPtr.Size)));
                var value = Marshal.PtrToStructure<MpvNode>(map.Values + (k * NodeSize));

                switch (key)
                {
                    case "title" when value.Format == MpvNative.NodeString:
                        title = Utf8Buffer.Read(value.U) ?? "";
                        break;

                    case "time" when value.Format == MpvNative.FormatDouble:
                        // the union holds the raw double bits inline (flag, pointer, value — never dereference for scalars)
                        time = BitConverter.Int64BitsToDouble(value.U.ToInt64());
                        hasTime = true;
                        break;
                }
            }

            if (hasTime)
                chapters.Add(new ChapterInfo(time, title));
        }

        return chapters;
    }
}
