using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace MetroBridge
{
    /// <summary>Converts the lists of HidHide. Its driver stores what it is given without checking it, so only well-formed lists are made here.</summary>
    public static class MultiString
    {
        /// <summary>Every string ends with a NUL and the list with one more. An empty list is two NULs, like the driver writes it.</summary>
        public static byte[] Encode(IReadOnlyCollection<string> strings)
        {
            var text = new StringBuilder();
            foreach (string item in strings)
            {
                if (string.IsNullOrEmpty(item) || item.Contains('\0')) throw new ArgumentException("A list entry is empty or contains a NUL.", nameof(strings));
                text.Append(item).Append('\0');
            }
            if (strings.Count == 0) text.Append('\0');
            text.Append('\0');
            // Copies the characters as they are. An encoder would replace those it finds invalid in the entries of others.
            return MemoryMarshal.AsBytes(text.ToString().AsSpan()).ToArray();
        }

        /// <summary>
        /// Reads up to the end of the list. The driver reports about twice the size it fills, so what follows is not part of it
        /// and a buffer that was read must never be written back. It returns an empty list as a single NUL.
        /// </summary>
        public static List<string> Decode(ReadOnlySpan<byte> data)
        {
            var result = new List<string>();
            var rest = MemoryMarshal.Cast<byte, char>(data);
            while (data.Length % sizeof(char) == 0)
            {
                int length = rest.IndexOf('\0');
                if (length < 0) break;
                if (length == 0) return result;
                result.Add(new string(rest[..length]));
                rest = rest[(length + 1)..];
            }
            throw new InvalidDataException(Strings.Current.Get("error.hidhide.list"));
        }
    }
}
