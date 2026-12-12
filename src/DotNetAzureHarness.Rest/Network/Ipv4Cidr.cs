using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace DotNetAzureHarness.Rest;

/// <summary>An IPv4 network: a network address and a prefix length.</summary>
public readonly record struct Ipv4Cidr
{
    private Ipv4Cidr(uint start, int prefix)
    {
        Start = start;
        Prefix = prefix;
    }

    /// <summary>The network address as a number.</summary>
    public uint Start { get; }

    /// <summary>The prefix length, 0 to 32.</summary>
    public int Prefix { get; }

    /// <summary>The last address as a number.</summary>
    public uint End => (uint)(Start + (1UL << (32 - Prefix)) - 1);

    /// <summary>Parses <c>a.b.c.d/n</c>; the address must be the network address of that prefix.</summary>
    public static Ipv4Cidr Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var parts = text.Split('/');
        if (parts.Length != 2 || parts[0].Count(c => c == '.') != 3 || !IPAddress.TryParse(parts[0], out var ip) || ip.AddressFamily != AddressFamily.InterNetwork
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefix) || prefix > 32)
            throw new FormatException($"'{text}' is not an IPv4 CIDR.");
        var b = ip.GetAddressBytes();
        var start = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        if (start % (1UL << (32 - prefix)) != 0)
            throw new FormatException($"'{text}' does not start at the network address of a /{prefix}.");
        return new Ipv4Cidr(start, prefix);
    }

    /// <summary>The block of <paramref name="prefix"/> bits starting <paramref name="offset"/> addresses after the start of this one.</summary>
    public Ipv4Cidr Slice(uint offset, int prefix)
    {
        var slice = new Ipv4Cidr(Start + offset, prefix);
        if (prefix < Prefix || slice.Start % (1UL << (32 - prefix)) != 0 || !Contains(slice))
            throw new ArgumentException($"/{prefix} at offset {offset} is not a block of {this}.", nameof(offset));
        return slice;
    }

    /// <summary>True when the whole of <paramref name="other"/> is inside this network.</summary>
    public bool Contains(Ipv4Cidr other) => other.Start >= Start && other.End <= End;

    /// <summary>True when the two networks share an address.</summary>
    public bool Overlaps(Ipv4Cidr other) => Start <= other.End && other.Start <= End;

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Start >> 24}.{(Start >> 16) & 255}.{(Start >> 8) & 255}.{Start & 255}/{Prefix}");
}
