using GP32.Link.Core.Fxe;
using Xunit;

namespace GP32.Link.Tests;

public sealed class FxeDecryptFuzzTests
{
    [Fact]
    public void Decrypt_FixedSeedMutationsThrowOnlyFxeExceptionAndNeverChangeInput()
    {
        var valid = FxeFixture.Build(payload: Enumerable.Range(0, 128).Select(value => (byte)value).ToArray(), key: [0x12, 0x34, 0x56, 0x78]);
        var random = new Random(20261209);

        for (var index = 0; index < 2_000; index++)
        {
            var input = (byte[])valid.Clone();
            if ((index & 1) == 0)
            {
                var byteIndex = random.Next(input.Length);
                input[byteIndex] ^= (byte)(1 << random.Next(8));
            }
            else
            {
                input = input[..random.Next(input.Length)];
            }

            var before = (byte[])input.Clone();
            var exception = Record.Exception(() => FxeDecrypt.Decrypt(input, out _));

            Assert.True(exception is null or FxeException,
                $"Mutation {index} escaped as {exception?.GetType().FullName}: {exception?.Message}");
            Assert.Equal(before, input);
        }
    }
}
