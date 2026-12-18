using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Pagearr.Core.Download.Clients;

/// <summary>Info hash helpers for .torrent files and magnet links.</summary>
public static partial class TorrentInfo
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Lower-case hex SHA-1 of the bencoded "info" dictionary, taken byte for byte from the file.</summary>
    public static string InfoHash(byte[] torrent)
    {
        var pos = 0;
        if (torrent.Length == 0 || torrent[0] != (byte)'d')
        {
            throw new FormatException("Not a torrent file.");
        }

        pos++;
        while (pos < torrent.Length && torrent[pos] != (byte)'e')
        {
            var key = ReadString(torrent, ref pos);
            var start = pos;
            Skip(torrent, ref pos);
            if (key.SequenceEqual("info"u8))
            {
                return Convert.ToHexStringLower(SHA1.HashData(torrent.AsSpan(start, pos - start)));
            }
        }

        throw new FormatException("Torrent has no info dictionary.");
    }

    /// <summary>Lower-case hex info hash from a magnet link (btih as 40 hex or 32 base32 characters).</summary>
    public static string MagnetHash(string magnet)
    {
        var m = BtihRegex().Match(magnet);
        if (!m.Success)
        {
            throw new FormatException("Magnet link has no info hash.");
        }

        var v = m.Groups[1].Value;
        if (v.Length == 40 && v.All(Uri.IsHexDigit))
        {
            return v.ToLowerInvariant();
        }

        if (v.Length == 32)
        {
            return Base32ToHex(v.ToUpperInvariant());
        }

        throw new FormatException("Magnet link has an invalid info hash.");
    }

    private static string Base32ToHex(string s)
    {
        var bytes = new byte[20];
        var bits = 0;
        var buffer = 0;
        var n = 0;
        foreach (var c in s)
        {
            var idx = Base32Alphabet.IndexOf(c, StringComparison.Ordinal);
            if (idx < 0)
            {
                throw new FormatException("Magnet link has an invalid info hash.");
            }

            buffer = (buffer << 5) | idx;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes[n++] = (byte)((buffer >> bits) & 0xFF);
            }
        }

        return Convert.ToHexStringLower(bytes);
    }

    private static ReadOnlySpan<byte> ReadString(byte[] d, ref int pos)
    {
        var colon = Array.IndexOf(d, (byte)':', pos);
        if (colon < 0 || !int.TryParse(System.Text.Encoding.ASCII.GetString(d, pos, colon - pos), out var len) || len < 0 || colon + 1 + len > d.Length)
        {
            throw new FormatException("Invalid bencode string.");
        }

        var span = d.AsSpan(colon + 1, len);
        pos = colon + 1 + len;
        return span;
    }

    private static void Skip(byte[] d, ref int pos)
    {
        if (pos >= d.Length)
        {
            throw new FormatException("Unexpected end of bencode data.");
        }

        switch ((char)d[pos])
        {
            case 'i':
                var e = Array.IndexOf(d, (byte)'e', pos);
                if (e < 0)
                {
                    throw new FormatException("Invalid bencode integer.");
                }

                pos = e + 1;
                break;
            case 'l':
            case 'd':
                pos++;
                while (pos < d.Length && d[pos] != (byte)'e')
                {
                    Skip(d, ref pos);
                }

                if (pos >= d.Length)
                {
                    throw new FormatException("Unexpected end of bencode data.");
                }

                pos++;
                break;
            default:
                ReadString(d, ref pos);
                break;
        }
    }

    [GeneratedRegex("urn:btih:([A-Za-z0-9]+)", RegexOptions.IgnoreCase)]
    private static partial Regex BtihRegex();
}
