using GP32.Link.Core.Protocol;
using Xunit;
using Xunit.Sdk;

namespace GP32.Link.Tests;

public sealed class GpPathWireTests
{
    [Fact]
    public void RandomPrintableAsciiPaths_RoundTripThroughWireFormat()
    {
        for (var i = 0; i < 500; i++)
        {
            var seed = 20261209 + i;
            try
            {
                var random = new Random(seed);
                var directory = GpPath.Root;
                var depth = random.Next(0, 7);
                for (var segment = 0; segment < depth; segment++)
                    directory = GpPath.Combine(directory, NextName(random));

                var name = NextName(random);
                var combined = GpPath.Combine(directory, name);
                var wire = GpPath.ToWire(combined, isDirectory: false);

                Assert.True(wire.StartsWith(@"gp:\", StringComparison.Ordinal), $"seed={seed}; wire path has no GP32 root.");
                Assert.EndsWith("\\", GpPath.ToWire(GpPath.Normalize(combined), isDirectory: true));
                Assert.Equal(wire, GpPath.ToWire(wire, isDirectory: false));

                var (wireDirectory, wireName) = GpPath.Split(wire);
                Assert.Equal(name, wireName);
                Assert.Equal(GpPath.Normalize(combined), GpPath.Combine(wireDirectory ?? GpPath.Root, wireName));
            }
            catch (Exception exception)
            {
                throw new XunitException($"seed={seed}: {exception}");
            }
        }
    }

    private static string NextName(Random random)
    {
        while (true)
        {
            var length = random.Next(1, 13);
            var chars = new char[length];
            for (var index = 0; index < chars.Length; index++)
            {
                var value = random.Next(0x20, 0x7F);
                while (value is '\\' or '/' or ':')
                    value = random.Next(0x20, 0x7F);
                chars[index] = (char)value;
            }

            var name = new string(chars);
            if (name is not ("." or ".."))
                return name;
        }
    }
}
