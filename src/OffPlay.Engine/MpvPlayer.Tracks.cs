using System.Globalization;
using System.Runtime.InteropServices;
using OffPlay.Core.Media;

namespace OffPlay.Engine;

/// <summary>Audio and subtitle tracks of the playing file: list them, switch between them.</summary>
public sealed partial class MpvPlayer
{
    /// <summary>Every track of the current file, in the engine's order. Empty when nothing is loaded.</summary>
    public IReadOnlyList<MediaTrack> GetTracks()
    {
        if (_ctx == IntPtr.Zero || !HasMedia)
            return [];

        try
        {
            if (ReadNodeProperty("track-list") is not List<object?> entries)
                return [];

            var tracks = new List<MediaTrack>();
            foreach (object? entry in entries)
            {
                if (entry is not Dictionary<string, object?> map)
                    continue;

                MediaTrackKind? kind = (map.GetValueOrDefault("type") as string) switch
                {
                    "video" => MediaTrackKind.Video,
                    "audio" => MediaTrackKind.Audio,
                    "sub" => MediaTrackKind.Subtitle,
                    _ => null,
                };

                if (kind is null || map.GetValueOrDefault("id") is not long id)
                    continue;

                tracks.Add(new MediaTrack(
                    (int)id,
                    kind.Value,
                    map.GetValueOrDefault("lang") as string,
                    map.GetValueOrDefault("title") as string,
                    map.GetValueOrDefault("codec") as string,
                    map.GetValueOrDefault("demux-channel-count") is long channels ? (int)channels : null,
                    map.GetValueOrDefault("selected") is true));
            }

            return tracks;
        }
        catch
        {
            return []; // track menus are a convenience, never a failure
        }
    }

    public void SetAudioTrack(int id)
        => Check(Command("set", "aid", id.ToString(CultureInfo.InvariantCulture)), "set audio track");

    /// <summary>Selects a subtitle track, or switches subtitles off with null.</summary>
    public void SetSubtitleTrack(int? id)
        => Check(
            Command("set", "sid", id is { } value ? value.ToString(CultureInfo.InvariantCulture) : "no"),
            "set subtitle track");

    /// <summary>Reads a structured property into plain .NET values (string, bool, long, double, list, map).</summary>
    private object? ReadNodeProperty(string name)
    {
        IntPtr namePtr = Utf8Buffer.Alloc(name);
        IntPtr nodePtr = Marshal.AllocHGlobal(NodeSize);
        try
        {
            Marshal.WriteInt64(nodePtr, 0);
            Marshal.WriteInt64(nodePtr, 8, 0);

            if (MpvNative.mpv_get_property(_ctx, namePtr, MpvNative.FormatNode, nodePtr) < 0)
                return null;

            try
            {
                return ReadNode(nodePtr);
            }
            finally
            {
                MpvNative.mpv_free_node_contents(nodePtr);
            }
        }
        finally
        {
            Utf8Buffer.Free(namePtr);
            Marshal.FreeHGlobal(nodePtr);
        }
    }

    private static object? ReadNode(IntPtr nodePtr)
    {
        var node = Marshal.PtrToStructure<MpvNode>(nodePtr);
        switch (node.Format)
        {
            case MpvNative.FormatString:
                return Utf8Buffer.Read(node.U);

            case MpvNative.FormatFlag:
                return (node.U.ToInt64() & 0xFFFFFFFF) != 0; // the union holds an int

            case MpvNative.FormatInt64:
                return node.U.ToInt64();

            case MpvNative.FormatDouble:
                return BitConverter.Int64BitsToDouble(node.U.ToInt64());

            case MpvNative.NodeArray when node.U != IntPtr.Zero:
            {
                var list = Marshal.PtrToStructure<MpvNodeList>(node.U);
                var items = new List<object?>(list.Num);
                for (int i = 0; i < list.Num; i++)
                    items.Add(ReadNode(list.Values + (i * NodeSize)));
                return items;
            }

            case MpvNative.NodeMap when node.U != IntPtr.Zero:
            {
                var list = Marshal.PtrToStructure<MpvNodeList>(node.U);
                var map = new Dictionary<string, object?>(list.Num);
                for (int i = 0; i < list.Num; i++)
                {
                    string? key = Utf8Buffer.Read(Marshal.ReadIntPtr(list.Keys + (i * IntPtr.Size)));
                    if (key is not null)
                        map[key] = ReadNode(list.Values + (i * NodeSize));
                }
                return map;
            }

            default:
                return null;
        }
    }
}
