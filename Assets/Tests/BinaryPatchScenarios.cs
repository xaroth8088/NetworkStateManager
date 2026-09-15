using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using BsDiff;
using NUnit.Framework;

namespace NSM.Tests
{
    [Category("BDD")]
    public class BinaryPatchScenarios
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(32)]
        [TestCase(256)]
        [TestCase(2048)]
        public void GivenDeterministicInsertionsDeletionsAndOverlappingMoves_WhenPatched_ThenEveryTargetByteIsReconstructed(int length)
        {
            var random = new Random(1731 + length);
            for (int sample = 0; sample < 160; sample++)
            {
                byte[] original = new byte[length];
                random.NextBytes(original);
                if (sample % 2 == 0)
                    for (int i = 0; i < original.Length; i++) original[i] %= 4;
                var target = original.ToList();
                for (int edit = 0; edit < 12; edit++)
                {
                    int position = random.Next(target.Count + 1);
                    int count = random.Next(1, 40);
                    switch (edit % 3)
                    {
                        case 0:
                            target.InsertRange(position, original.Skip(random.Next(length + 1)).Take(count));
                            break;
                        case 1:
                            target.RemoveRange(position, Math.Min(count, target.Count - position));
                            break;
                        case 2:
                            target.InsertRange(position, Enumerable.Range(0, count).Select(_ => (byte)random.Next(256)));
                            break;
                    }
                }
                using var patch = new MemoryStream();
                BinaryPatchUtility.Create(original, target.ToArray(), patch);
                using var source = new MemoryStream(original);
                using var result = new MemoryStream();
                BinaryPatchUtility.Apply(source, () => new MemoryStream(patch.ToArray()), result);
                Assert.That(result.ToArray(), Is.EqualTo(target), $"length={length}, sample={sample}");
                Assert.That(source.CanRead && patch.CanWrite && result.CanWrite, Is.True, "Caller-owned streams remain usable");
            }
        }

        [TestCase("oldData")]
        [TestCase("newData")]
        [TestCase("output")]
        public void GivenAMissingPatchCreationArgument_WhenCalled_ThenTheArgumentIsIdentified(string missing)
        {
            using var output = new MemoryStream();
            var error = Assert.Throws<ArgumentNullException>(() => BinaryPatchUtility.Create(
                missing == "oldData" ? null : Array.Empty<byte>(),
                missing == "newData" ? null : Array.Empty<byte>(), missing == "output" ? null : output));
            Assert.That(error.ParamName, Is.EqualTo(missing));
        }

        [TestCase("input")]
        [TestCase("openPatchStream")]
        [TestCase("output")]
        public void GivenAMissingPatchApplicationArgument_WhenCalled_ThenTheArgumentIsIdentified(string missing)
        {
            using var input = new MemoryStream();
            using var output = new MemoryStream();
            var error = Assert.Throws<ArgumentNullException>(() => BinaryPatchUtility.Apply(
                missing == "input" ? null : input,
                missing == "openPatchStream" ? null : () => new MemoryStream(), missing == "output" ? null : output));
            Assert.That(error.ParamName, Is.EqualTo(missing));
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void GivenAnUnsupportedOutputStream_WhenCreatingAPatch_ThenItIsRejectedBeforeWriting(bool seek, bool write)
        {
            using var output = new LimitedStream(true, seek, write);
            Assert.Throws<ArgumentException>(() => BinaryPatchUtility.Create(Array.Empty<byte>(), Array.Empty<byte>(), output));
            Assert.That(output.Length, Is.Zero);
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void GivenAnUnsupportedPatchStream_WhenApplying_ThenItIsRejectedBeforeReading(bool read, bool seek)
        {
            using var input = new MemoryStream();
            using var output = new MemoryStream();
            Assert.Throws<ArgumentException>(() => BinaryPatchUtility.Apply(input, () => new LimitedStream(read, seek, true), output));
            Assert.That(output.Length, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(8)]
        [TestCase(16)]
        [TestCase(24)]
        public void GivenAnInvalidSignatureOrNegativeLength_WhenAPatchIsRead_ThenItIsRejected(int offset)
        {
            byte[] header = new byte[32];
            Array.Copy(System.Text.Encoding.ASCII.GetBytes("BSDIFF40"), header, 8);
            if (offset == 0) header[0] = 0;
            else { header[offset] = 1; header[offset + 7] = 128; }
            using var input = new MemoryStream();
            using var output = new MemoryStream();
            Assert.Throws<InvalidOperationException>(() => BinaryPatchUtility.Apply(input, () => new MemoryStream(header), output));
            Assert.That(output.Length, Is.Zero);
        }

        [TestCase(2, 0)]
        [TestCase(0, 2)]
        public void GivenAControlBlockThatExceedsTheDeclaredTarget_WhenApplied_ThenNoOversizedOutputIsWritten(long diff, long extra)
        {
            byte[] patch = Patch(1, diff, extra);
            using var input = new MemoryStream(new byte[2]);
            using var output = new MemoryStream();
            Assert.Throws<InvalidOperationException>(() => BinaryPatchUtility.Apply(input, () => new MemoryStream(patch), output));
            Assert.That(output.Length, Is.Zero);
        }

        [TestCase("stream")]
        [TestCase("buffer")]
        [TestCase("offset")]
        [TestCase("count")]
        public void GivenInvalidExactReadArguments_WhenValidated_ThenTheInvalidBufferRangeIsRejected(string missing)
        {
            var method = typeof(BinaryPatchUtility).GetMethod("ReadExactly", BindingFlags.NonPublic | BindingFlags.Static,
                null, new[] { typeof(Stream), typeof(byte[]), typeof(int), typeof(int) }, null);
            using var source = new MemoryStream(new byte[1]);
            var error = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, new object[] {
                missing == "stream" ? null : source, missing == "buffer" ? null : new byte[1],
                missing == "offset" ? -1 : 0, missing == "count" ? 2 : 1 }));
            Assert.That(error.InnerException, Is.InstanceOf<ArgumentException>());
            Assert.That(((ArgumentException)error.InnerException).ParamName, Is.EqualTo(missing));
        }

        [Test]
        public void GivenANegativeExactReadLength_WhenRequested_ThenItFailsBeforeAllocation()
        {
            var method = typeof(BinaryPatchUtility).GetMethod("ReadExactly", BindingFlags.NonPublic | BindingFlags.Static,
                null, new[] { typeof(Stream), typeof(int) }, null);
            using var input = new MemoryStream();
            var error = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, new object[] { input, -1 }));
            Assert.That(error.InnerException, Is.TypeOf<ArgumentOutOfRangeException>());
        }

        private static byte[] Patch(long size, long diff, long extra)
        {
            using var control = new MemoryStream();
            using (var compressed = new GZipStream(control, CompressionLevel.Optimal, true))
                foreach (long value in new[] { diff, extra, 0L })
                    compressed.Write(BitConverter.GetBytes(value), 0, 8);
            using var result = new MemoryStream();
            result.Write(System.Text.Encoding.ASCII.GetBytes("BSDIFF40"), 0, 8);
            foreach (long value in new[] { control.Length, 0L, size }) result.Write(BitConverter.GetBytes(value), 0, 8);
            control.Position = 0;
            control.CopyTo(result);
            return result.ToArray();
        }

        private sealed class LimitedStream : MemoryStream
        {
            private readonly bool read, seek, write;
            public LimitedStream(bool read, bool seek, bool write) { this.read = read; this.seek = seek; this.write = write; }
            public override bool CanRead => read;
            public override bool CanSeek => seek;
            public override bool CanWrite => write;
        }
    }
}
