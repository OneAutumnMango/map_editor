using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MapEditor.Format.Sync;
using Xunit;

namespace MapEditor.Format.Tests
{
    public class SyncProtocolTests
    {
        private static readonly string ShaA = new string('a', 64);

        [Fact]
        public void Sha256HexMatchesKnownVector()
        {
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                MapHash.Sha256Hex(Encoding.ASCII.GetBytes("abc")));
            Assert.True(MapHash.IsSha256Hex(ShaA));
            Assert.False(MapHash.IsSha256Hex(new string('A', 64)));
            Assert.False(MapHash.IsSha256Hex("abc"));
            Assert.Equal("aaaaaaaa", MapHash.Short(ShaA));
        }

        [Fact]
        public void Protocol_VersionBumped() => Assert.Equal(3, SyncLimits.ProtocolVersion); // 3: map count in the announce

        [Fact]
        public void AnnounceRoundTrips()
        {
            var a = new AnnounceMessage { MapId = "my-map", MapVersion = "1.2.0", Sha256 = ShaA, Length = 12345, HostLevel = "Level1" };
            var b = SyncMessages.DecodeAnnounce(SyncMessages.Encode(a));
            Assert.Equal(SyncLimits.ProtocolVersion, b.ProtocolVersion);
            Assert.Equal("my-map", b.MapId);
            Assert.Equal("1.2.0", b.MapVersion);
            Assert.Equal(ShaA, b.Sha256);
            Assert.Equal(12345, b.Length);
            Assert.Equal("Level1", b.HostLevel);
            Assert.False(b.IsStock);
        }

        [Fact]
        public void StockAnnounceRoundTrips()
        {
            var b = SyncMessages.DecodeAnnounce(SyncMessages.Encode(new AnnounceMessage()));
            Assert.True(b.IsStock);
            Assert.Null(MapResolver.CheckAnnounce(b));
        }

        [Fact]
        public void OtherProtocolVersionIsReadButRejected()
        {
            var bytes = SyncMessages.Encode(new AnnounceMessage { ProtocolVersion = 99, MapId = "my-map", Sha256 = ShaA, Length = 10 });
            var b = SyncMessages.DecodeAnnounce(bytes.Take(4).ToArray()); // a future layout may be anything after the version
            Assert.Equal(99, b.ProtocolVersion);
            Assert.Contains("protocol version 99", MapResolver.CheckAnnounce(b));
        }

        [Fact]
        public void RequestChunkAndAckRoundTrip()
        {
            var r = SyncMessages.DecodeRequest(SyncMessages.Encode(new RequestMessage { MapId = "x-map", Sha256 = ShaA }));
            Assert.Equal("x-map", r.MapId);
            Assert.Equal(ShaA, r.Sha256);

            var c = SyncMessages.DecodeChunk(SyncMessages.Encode(new ChunkMessage { Sha256 = ShaA, Index = 3, Count = 7, Data = new byte[] { 1, 2, 3 } }));
            Assert.Equal(3, c.Index);
            Assert.Equal(7, c.Count);
            Assert.Equal(new byte[] { 1, 2, 3 }, c.Data);

            var k = SyncMessages.DecodeAck(SyncMessages.Encode(new AckMessage { Sha256 = ShaA, Status = AckStatus.Rejected, Message = "bad" }));
            Assert.Equal(AckStatus.Rejected, k.Status);
            Assert.Equal("bad", k.Message);
        }

        [Fact]
        public void FullSizeChunkFitsTheMessageLimit()
        {
            var bytes = SyncMessages.Encode(new ChunkMessage { Sha256 = ShaA, Index = 0, Count = 1, Data = new byte[SyncLimits.ChunkSize] });
            Assert.True(bytes.Length <= SyncLimits.MaxMessageBytes);
            Assert.Equal(SyncLimits.ChunkSize, SyncMessages.DecodeChunk(bytes).Data.Length);
        }

        [Fact]
        public void MalformedMessagesThrowProtocolErrors()
        {
            var good = SyncMessages.Encode(new AnnounceMessage { MapId = "my-map", Sha256 = ShaA, Length = 10, HostLevel = "L" });
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeAnnounce(good.Take(good.Length - 1).ToArray()));
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeAnnounce(good.Concat(new byte[] { 0 }).ToArray()));
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeAnnounce(new byte[SyncLimits.MaxMessageBytes + 1]));
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeAnnounce(null));

            // Chunk claiming more data than the chunk size.
            var chunk = SyncMessages.Encode(new ChunkMessage { Sha256 = ShaA, Data = new byte[4] });
            int lenOffset = 2 + 64 + 4 + 4;
            BitConverter.GetBytes(SyncLimits.ChunkSize + 1).CopyTo(chunk, lenOffset);
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeChunk(chunk));

            // Over-long string field.
            Assert.Throws<SyncProtocolException>(() => SyncMessages.Encode(new RequestMessage { MapId = new string('x', SyncLimits.MaxStringBytes + 1) }));
            var ack = new byte[] { 0, 0, 9, 0, 0 }; // empty sha, status 9, empty text
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeAck(ack));
        }

        [Fact]
        public void TruncateKeepsAckTextEncodable()
        {
            var t = SyncMessages.Truncate(new string('\u20ac', 500));
            var bytes = SyncMessages.Encode(new AckMessage { Sha256 = ShaA, Status = AckStatus.Error, Message = t });
            Assert.StartsWith("\u20ac", SyncMessages.DecodeAck(bytes).Message);
        }

        [Fact]
        public void CheckAnnounceRejectsUnsafeOrOversizeData()
        {
            Assert.NotNull(MapResolver.CheckAnnounce(new AnnounceMessage { MapId = "../evil", Sha256 = ShaA, Length = 10 }));
            Assert.NotNull(MapResolver.CheckAnnounce(new AnnounceMessage { MapId = "good-id", Sha256 = "zz", Length = 10 }));
            Assert.NotNull(MapResolver.CheckAnnounce(new AnnounceMessage { MapId = "good-id", Sha256 = ShaA, Length = SyncLimits.MaxMapBytes + 1 }));
            Assert.NotNull(MapResolver.CheckAnnounce(new AnnounceMessage { MapId = "good-id", Sha256 = ShaA, Length = 0 }));
            Assert.Null(MapResolver.CheckAnnounce(new AnnounceMessage { MapId = "good-id", Sha256 = ShaA, Length = 10 }));
            Assert.Throws<ArgumentException>(() => MapResolver.ReceivedFileName("a/b", ShaA));
            Assert.Equal("good-id-aaaaaaaa.ssmap.json", MapResolver.ReceivedFileName("good-id", ShaA));
        }
    }

    public class TransferTests
    {
        private static byte[] Bytes(int n, int seed = 1)
        {
            var b = new byte[n];
            new Random(seed).NextBytes(b);
            return b;
        }

        [Fact]
        public void ChunkCountUses32KbChunks()
        {
            Assert.Equal(32768, SyncLimits.ChunkSize);
            Assert.Equal(1, ChunkSplitter.ChunkCount(1));
            Assert.Equal(1, ChunkSplitter.ChunkCount(32768));
            Assert.Equal(2, ChunkSplitter.ChunkCount(32769));
            Assert.Equal(160, SyncLimits.MaxChunks);
        }

        [Fact]
        public void OutOfOrderAndDuplicateChunksAssemble()
        {
            var data = Bytes(100_000);
            var sha = MapHash.Sha256Hex(data);
            var chunks = ChunkSplitter.Split(data, sha).ToList();
            Assert.Equal(4, chunks.Count);
            var asm = new TransferAssembler(sha, data.Length);
            foreach (var i in new[] { 3, 1, 1, 0 }) Assert.Equal(AssemblyState.InProgress, asm.Accept(chunks[i]));
            Assert.Equal(AssemblyState.Complete, asm.Accept(chunks[2]));
            Assert.Equal(data, asm.Bytes);
        }

        [Fact]
        public void CorruptChunkFailsTheHashCheck()
        {
            var data = Bytes(70_000);
            var sha = MapHash.Sha256Hex(data);
            var chunks = ChunkSplitter.Split(data, sha).ToList();
            chunks[1].Data[5] ^= 0xFF;
            var asm = new TransferAssembler(sha, data.Length);
            asm.Accept(chunks[0]);
            asm.Accept(chunks[1]);
            Assert.Equal(AssemblyState.Failed, asm.Accept(chunks[2]));
            Assert.Contains("SHA-256 mismatch", asm.Error);
            Assert.Null(asm.Bytes);
        }

        [Fact]
        public void ConflictingDuplicateFails()
        {
            var data = Bytes(40_000);
            var sha = MapHash.Sha256Hex(data);
            var c0 = ChunkSplitter.Chunk(data, sha, 0);
            var asm = new TransferAssembler(sha, data.Length);
            asm.Accept(c0);
            var forged = new ChunkMessage { Sha256 = sha, Index = 0, Count = c0.Count, Data = (byte[])c0.Data.Clone() };
            forged.Data[0] ^= 1;
            Assert.Equal(AssemblyState.Failed, asm.Accept(forged));
        }

        [Fact]
        public void ChunksForAnotherHashOrWithWrongShapeFail()
        {
            var data = Bytes(40_000);
            var sha = MapHash.Sha256Hex(data);

            var wrongHash = new TransferAssembler(sha, data.Length);
            Assert.Equal(AssemblyState.Failed, wrongHash.Accept(ChunkSplitter.Chunk(data, new string('b', 64), 0)));

            var wrongCount = new TransferAssembler(sha, data.Length);
            var c = ChunkSplitter.Chunk(data, sha, 0);
            c.Count = 5;
            Assert.Equal(AssemblyState.Failed, wrongCount.Accept(c));

            var badIndex = new TransferAssembler(sha, data.Length);
            var d = ChunkSplitter.Chunk(data, sha, 1);
            d.Index = 2;
            Assert.Equal(AssemblyState.Failed, badIndex.Accept(d));

            var oversizeChunk = new TransferAssembler(sha, data.Length);
            var e = ChunkSplitter.Chunk(data, sha, 1);
            e.Data = new byte[e.Data.Length + 1];
            Assert.Equal(AssemblyState.Failed, oversizeChunk.Accept(e));
        }

        [Fact]
        public void OversizeOrBogusAnnounceFailsImmediately()
        {
            Assert.Equal(AssemblyState.Failed, new TransferAssembler(new string('a', 64), SyncLimits.MaxMapBytes + 1).State);
            Assert.Equal(AssemblyState.Failed, new TransferAssembler(new string('a', 64), 0).State);
            Assert.Equal(AssemblyState.Failed, new TransferAssembler("nope", 10).State);
        }

        [Fact]
        public void FailedTransferStaysFailed()
        {
            var data = Bytes(10);
            var sha = MapHash.Sha256Hex(data);
            var asm = new TransferAssembler(sha, data.Length);
            asm.Fail("timed out");
            Assert.Equal(AssemblyState.Failed, asm.Accept(ChunkSplitter.Chunk(data, sha, 0)));
            Assert.Equal("timed out", asm.Error);
        }
    }

    public class HostTransferSchedulerTests
    {
        private static readonly byte[] Data = new byte[100_000];
        private static readonly string Sha = MapHash.Sha256Hex(Data);

        [Fact]
        public void IgnoresOtherHashesAndStock()
        {
            var s = new HostTransferScheduler();
            Assert.Equal(RequestResult.WrongHash, s.Request(1, Sha)); // stock: nothing served
            s.SetCurrent(Data, Sha);
            Assert.Equal(RequestResult.WrongHash, s.Request(1, new string('b', 64)));
            Assert.Equal(RequestResult.Started, s.Request(1, Sha));
        }

        [Fact]
        public void OneTransferPerClientAndFourAtOnce()
        {
            var s = new HostTransferScheduler();
            s.SetCurrent(Data, Sha);
            for (ulong c = 1; c <= 4; c++) Assert.Equal(RequestResult.Started, s.Request(c, Sha));
            Assert.Equal(RequestResult.AlreadyActive, s.Request(2, Sha));
            Assert.Equal(RequestResult.Queued, s.Request(5, Sha));
            Assert.Equal(RequestResult.Queued, s.Request(6, Sha));
            Assert.Equal(RequestResult.AlreadyActive, s.Request(5, Sha));
            Assert.Equal(4, s.ActiveCount);

            var batch = s.NextChunks(4 * SyncLimits.ChunkSize, out var used);
            Assert.Equal(new ulong[] { 1, 2, 3, 4 }, batch.Select(kv => kv.Key).ToArray());
            Assert.Equal(4 * SyncLimits.ChunkSize, used);

            Assert.Equal(new ulong[] { 5 }, s.Finish(3).ToArray());
            Assert.Empty(s.Finish(100)); // unknown client: nothing changes
            Assert.Equal(new ulong[] { 6 }, s.Finish(1).ToArray());
            Assert.Equal(0, s.QueuedCount);
        }

        [Fact]
        public void HandsOutEveryChunkOnceThenWaitsForAck()
        {
            var s = new HostTransferScheduler();
            s.SetCurrent(Data, Sha);
            s.Request(7, Sha);
            var got = new List<int>();
            for (int frame = 0; frame < 10; frame++) got.AddRange(s.NextChunks(2 * SyncLimits.ChunkSize, out _).Select(kv => kv.Value.Index));
            Assert.Equal(new[] { 0, 1, 2, 3 }, got.ToArray());
            Assert.True(s.AllChunksSent(7));
            Assert.True(s.IsBusy(7));
            s.Finish(7);
            Assert.False(s.IsBusy(7));
        }

        [Fact]
        public void BudgetLimitsBytesAndIsSharedRoundRobin()
        {
            var s = new HostTransferScheduler();
            s.SetCurrent(Data, Sha);
            s.Request(1, Sha);
            s.Request(2, Sha);
            Assert.Empty(s.NextChunks(SyncLimits.ChunkSize - 1, out var none));
            Assert.Equal(0, none);

            var order = new List<ulong>();
            for (int frame = 0; frame < 3; frame++)
            {
                var b = s.NextChunks(SyncLimits.ChunkSize, out var used); // one chunk per call
                Assert.Single(b);
                Assert.Equal(SyncLimits.ChunkSize, used);
                order.Add(b[0].Key);
            }
            Assert.Equal(new ulong[] { 1, 2, 1 }, order.ToArray());
        }

        [Fact]
        public void PacingAt160KbPerSecondSendsAFiveMbMapInAboutThirtySeconds()
        {
            var big = new byte[(int)SyncLimits.MaxMapBytes];
            var s = new HostTransferScheduler();
            s.SetCurrent(big, MapHash.Sha256Hex(big));
            s.Request(1, s.CurrentSha256);
            float budget = 0, t = 0, dt = 1f / 60f;
            while (!s.AllChunksSent(1) && t < 120)
            {
                budget = Math.Min(budget + SyncLimits.HostSendBytesPerSecond * dt, SyncLimits.HostSendBurstBytes);
                s.NextChunks((long)budget, out var used);
                budget -= used;
                t += dt;
            }
            Assert.InRange(t, 30f, 34f);
        }

        [Fact]
        public void ResendRequeuesOnlySentValidIndexesOnce()
        {
            var s = new HostTransferScheduler();
            s.SetCurrent(Data, Sha);
            s.Request(1, Sha);
            s.NextChunks(2 * SyncLimits.ChunkSize, out _); // chunks 0 and 1 sent
            Assert.Equal(0, s.Resend(1, new string('b', 64), new[] { 0 })); // other hash
            Assert.Equal(0, s.Resend(9, Sha, new[] { 0 }));                  // no transfer
            Assert.Equal(1, s.Resend(1, Sha, new[] { 1, 1, -1, 2, 99 }));    // 1 only: dup, range, not sent yet
            Assert.Equal(1, s.Resend(1, Sha, new[] { 0, 1 }));               // 1 already queued
            var next = s.NextChunks(10 * SyncLimits.ChunkSize, out _).Select(kv => kv.Value.Index).ToArray();
            Assert.Equal(new[] { 1, 0, 2, 3 }, next); // resends first
            Assert.True(s.AllChunksSent(1));
            s.Resend(1, Sha, new[] { 3 });
            Assert.False(s.AllChunksSent(1));
        }

        [Fact]
        public void NewMapDropsRunningTransfers()
        {
            var s = new HostTransferScheduler();
            s.SetCurrent(Data, Sha);
            s.Request(1, Sha);
            var other = new byte[10];
            s.SetCurrent(other, MapHash.Sha256Hex(other));
            Assert.Equal(0, s.ActiveCount);
            Assert.Equal(RequestResult.WrongHash, s.Request(1, Sha));
        }
    }

    public class ResendTests
    {
        private static readonly byte[] Data = new byte[10 * SyncLimits.ChunkSize];
        private static readonly string Sha = MapHash.Sha256Hex(Data);

        [Fact]
        public void MissingIndexesAreAscendingAndCapped()
        {
            var big = new byte[100 * SyncLimits.ChunkSize];
            var sha = MapHash.Sha256Hex(big);
            var asm = new TransferAssembler(sha, big.Length);
            asm.Accept(ChunkSplitter.Chunk(big, sha, 0));
            asm.Accept(ChunkSplitter.Chunk(big, sha, 2));
            var missing = asm.MissingIndexes(SyncLimits.MaxResendIndexes);
            Assert.Equal(SyncLimits.MaxResendIndexes, missing.Length);
            Assert.Equal(new[] { 1, 3, 4 }, missing.Take(3).ToArray());
        }

        [Fact]
        public void ResendMessageRoundTripsAndEnforcesCap()
        {
            var m = SyncMessages.DecodeResend(SyncMessages.Encode(new ResendMessage { Sha256 = Sha, Indexes = new[] { 4, 7 } }));
            Assert.Equal(new[] { 4, 7 }, m.Indexes);
            Assert.Throws<SyncProtocolException>(() => SyncMessages.Encode(new ResendMessage { Sha256 = Sha, Indexes = new int[SyncLimits.MaxResendIndexes + 1] }));
            var forged = SyncMessages.Encode(new ResendMessage { Sha256 = Sha, Indexes = new int[0] });
            BitConverter.GetBytes((ushort)(SyncLimits.MaxResendIndexes + 1)).CopyTo(forged, forged.Length - 2);
            Assert.Throws<SyncProtocolException>(() => SyncMessages.DecodeResend(forged));
        }

        [Fact]
        public void ResendIsDueWhenTheLastChunkArrivesWithGaps()
        {
            var asm = new TransferAssembler(Sha, Data.Length);
            var p = new ResendPolicy(0f);
            foreach (var i in new[] { 0, 1, 4, 9 }) // 2, 3, 5..8 were dropped by the sender
            {
                asm.Accept(ChunkSplitter.Chunk(Data, Sha, i));
                p.OnChunk(asm, 0.1f);
            }
            Assert.Equal(new[] { 2, 3, 5, 6, 7, 8 }, p.Poll(asm, 0.1f));
            Assert.Null(p.Poll(asm, 0.2f));            // not again right away
            asm.Accept(ChunkSplitter.Chunk(Data, Sha, 9)); // duplicate of the last chunk: ignored, no new tail trigger
            p.OnChunk(asm, 0.3f);
            Assert.Null(p.Poll(asm, 0.3f));
            Assert.Equal(new[] { 2, 3, 5, 6, 7, 8 }, p.Poll(asm, 0.3f + SyncLimits.ResendIdleSeconds)); // idle again
        }

        [Fact]
        public void ResendIsDueAfterIdleOnlyWhenChunksAreMissing()
        {
            var asm = new TransferAssembler(Sha, Data.Length);
            var p = new ResendPolicy(0f);
            asm.Accept(ChunkSplitter.Chunk(Data, Sha, 0));
            p.OnChunk(asm, 1f);
            Assert.Null(p.Poll(asm, 1f + SyncLimits.ResendIdleSeconds - 0.1f));
            Assert.Equal(9, p.Poll(asm, 1f + SyncLimits.ResendIdleSeconds).Length);
            for (int i = 1; i < 10; i++) asm.Accept(ChunkSplitter.Chunk(Data, Sha, i));
            Assert.Equal(AssemblyState.Complete, asm.State);
            Assert.Null(p.Poll(asm, 100f));
        }

        [Fact]
        public void LoopbackWithDroppedChunksRecoversThroughResend()
        {
            var data = new byte[20 * SyncLimits.ChunkSize + 77];
            new Random(5).NextBytes(data);
            var sha = MapHash.Sha256Hex(data);
            var host = new HostTransferScheduler();
            host.SetCurrent(data, sha);
            host.Request(1, sha);
            var asm = new TransferAssembler(sha, data.Length);
            var policy = new ResendPolicy(0f);
            var rnd = new Random(9);
            float t = 0;
            for (int frame = 0; frame < 5000 && asm.State == AssemblyState.InProgress; frame++, t += 0.1f)
            {
                foreach (var kv in host.NextChunks(SyncLimits.HostSendBurstBytes, out _))
                {
                    if (rnd.NextDouble() < 0.3) continue; // sender buffer overflow: dropped
                    asm.Accept(SyncMessages.DecodeChunk(SyncMessages.Encode(kv.Value)));
                    policy.OnChunk(asm, t);
                }
                var missing = policy.Poll(asm, t);
                if (missing != null)
                {
                    var msg = SyncMessages.DecodeResend(SyncMessages.Encode(new ResendMessage { Sha256 = sha, Indexes = missing }));
                    host.Resend(1, msg.Sha256, msg.Indexes);
                }
            }
            Assert.Equal(AssemblyState.Complete, asm.State);
            Assert.Equal(data, asm.Bytes);
        }
    }

    /// <summary>
    /// Loopback harness: host scheduler -> encoded chunk messages -> (tampering wire) -> decoded -> client assembler
    /// -> parse and validate, i.e. the whole pure pipeline without Netcode.
    /// </summary>
    public class LoopbackTransferTests
    {
        private static byte[] MapBytes(int pieces)
        {
            var doc = new MapDocument
            {
                Id = "loop-map", Name = "Loop", Author = "me", Version = "1.0.0", Host = "Level1", Difficulty = 3,
                Markers = new Markers { Start = new Pose(), Finish = new Pose(), Podium = new Pose() },
            };
            for (int i = 0; i < pieces; i++)
                doc.Pieces.Add(new PieceRef { Piece = "Level1/tile/t" + i, Pos = new float[] { i, 0, i * 2 } });
            return Encoding.UTF8.GetBytes(MapSerializer.Save(doc));
        }

        private static AnnounceMessage Announce(byte[] b) => SyncMessages.DecodeAnnounce(SyncMessages.Encode(new AnnounceMessage
        {
            MapId = "loop-map", MapVersion = "1.0.0", Sha256 = MapHash.Sha256Hex(b), Length = b.LongLength, HostLevel = "Level1",
        }));

        /// <summary>Runs a transfer; <paramref name="wire"/> may reorder, drop or change the encoded messages.</summary>
        private static (TransferAssembler asm, MapDocument doc, string error) Run(byte[] hostBytes, AnnounceMessage announce,
            Func<List<byte[]>, List<byte[]>> wire = null)
        {
            var host = new HostTransferScheduler();
            host.SetCurrent(hostBytes, MapHash.Sha256Hex(hostBytes));
            var request = SyncMessages.DecodeRequest(SyncMessages.Encode(new RequestMessage { MapId = announce.MapId, Sha256 = announce.Sha256 }));
            var asm = new TransferAssembler(announce.Sha256, announce.Length);
            if (host.Request(42, request.Sha256) == RequestResult.WrongHash) return (asm, null, "host ignored the request");

            var sent = new List<byte[]>();
            for (int frame = 0; frame < 1000 && !host.AllChunksSent(42); frame++)
                sent.AddRange(host.NextChunks(SyncLimits.HostSendBurstBytes, out _).Select(kv => SyncMessages.Encode(kv.Value)));
            foreach (var msg in wire != null ? wire(sent) : sent)
                if (asm.Accept(SyncMessages.DecodeChunk(msg)) != AssemblyState.InProgress) break;
            if (asm.State != AssemblyState.Complete) return (asm, null, asm.Error ?? "incomplete");
            var doc = MapResolver.ParseAndValidate(asm.Bytes, announce, h => h == "Level1", out var error);
            return (asm, doc, error);
        }

        [Fact]
        public void ValidMapArrivesIntact()
        {
            var b = MapBytes(1500);
            Assert.True(b.Length > 3 * SyncLimits.ChunkSize);
            var (asm, doc, error) = Run(b, Announce(b));
            Assert.Null(error);
            Assert.Equal(b, asm.Bytes);
            Assert.Equal(1500, doc.Pieces.Count);
        }

        [Fact]
        public void OutOfOrderDelivery()
        {
            var b = MapBytes(1500);
            var (_, doc, error) = Run(b, Announce(b), msgs => Enumerable.Reverse(msgs).ToList());
            Assert.Null(error);
            Assert.NotNull(doc);
        }

        [Fact]
        public void CorruptChunkIsRejected()
        {
            var b = MapBytes(1500);
            var (_, doc, error) = Run(b, Announce(b), msgs =>
            {
                msgs[1][msgs[1].Length - 10] ^= 0x20; // flip a data byte inside chunk 1
                return msgs;
            });
            Assert.Null(doc);
            Assert.Contains("SHA-256 mismatch", error);
        }

        [Fact]
        public void WrongHashAnnounceIsRejected()
        {
            var b = MapBytes(200);
            var a = Announce(b);
            a.Sha256 = MapHash.Sha256Hex(MapBytes(201)); // host announces one hash, serves other bytes
            var (_, doc, error) = Run(b, a);
            Assert.Null(doc);
            Assert.Equal("host ignored the request", error);
        }

        [Fact]
        public void ChunkFromAnotherMapIsRejected()
        {
            var b = MapBytes(1500);
            var a = Announce(b);
            var otherBytes = MapBytes(1400);
            var other = ChunkSplitter.Chunk(otherBytes, MapHash.Sha256Hex(otherBytes), 0);
            var (_, doc, error) = Run(b, a, msgs => new[] { SyncMessages.Encode(other) }.Concat(msgs).ToList());
            Assert.Null(doc);
            Assert.Contains("another map", error);
        }

        [Fact]
        public void OversizeMapIsRejectedBeforeAnyTransfer()
        {
            var a = new AnnounceMessage { MapId = "loop-map", Sha256 = new string('c', 64), Length = SyncLimits.MaxMapBytes + 1, HostLevel = "Level1" };
            Assert.NotNull(MapResolver.CheckAnnounce(a));
            Assert.Equal(AssemblyState.Failed, new TransferAssembler(a.Sha256, a.Length).State);
            Assert.Null(MapResolver.ParseAndValidate(new byte[SyncLimits.MaxMapBytes + 1], a, null, out var e));
            Assert.Contains("limit", e);
        }

        [Fact]
        public void VerifiedBytesThatAreNotAValidMapAreRejected()
        {
            var b = Encoding.UTF8.GetBytes("{\"formatVersion\":1,\"id\":\"loop-map\",\"host\":\"Level1\"}");
            var (_, doc, error) = Run(b, Announce(b));
            Assert.Null(doc);
            Assert.StartsWith("invalid map", error);
        }

        [Fact]
        public void ValidMapWithAnotherIdIsRejected()
        {
            var b = MapBytes(10);
            var a = Announce(b);
            a.MapId = "other-map";
            var (_, doc, error) = Run(b, a);
            Assert.Null(doc);
            Assert.Contains("differs from the announced", error);
        }
    }

    public class MapResolverTests : IDisposable
    {
        private readonly string _root;
        private readonly string _user;
        private readonly string _plugins;

        public MapResolverTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "mapsync_" + Guid.NewGuid().ToString("N"));
            _user = Path.Combine(_root, "user");
            _plugins = Path.Combine(_root, "plugins");
            Directory.CreateDirectory(_user);
            Directory.CreateDirectory(_plugins);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch { }
        }

        private static byte[] MapBytes(string id, string name = "N")
        {
            var doc = new MapDocument
            {
                Id = id, Name = name, Author = "me", Version = "1.0.0", Host = "Level1", Difficulty = 3,
                Pieces = new List<PieceRef> { new PieceRef { Piece = "Level1/tile/abc" } },
                Markers = new Markers { Start = new Pose(), Finish = new Pose(), Podium = new Pose() },
            };
            return Encoding.UTF8.GetBytes(MapSerializer.Save(doc));
        }

        private static AnnounceMessage Announce(string id, byte[] b) => new AnnounceMessage
        {
            MapId = id, MapVersion = "1.0.0", Sha256 = MapHash.Sha256Hex(b), Length = b.LongLength, HostLevel = "Level1",
        };

        private static bool Host(string h) => h == "Level1";

        private static string Put(string dir, string file, byte[] b)
        {
            Directory.CreateDirectory(dir);
            var p = Path.Combine(dir, file);
            File.WriteAllBytes(p, b);
            return p;
        }

        [Fact]
        public void UserCopyWinsOverPluginAndReceived()
        {
            var b = MapBytes("m-one");
            var a = Announce("m-one", b);
            var user = Put(_user, "x.ssmap.json", b);
            Put(Path.Combine(_plugins, "P", "maps"), "y.ssmap.json", b);
            MapResolver.SaveReceived(_user, a, b);
            var r = MapResolver.FindLocal(a, _user, _plugins, Host);
            Assert.Equal("user", r.Source);
            Assert.Equal(user, r.FilePath);
        }

        [Fact]
        public void PluginCopyThenReceived()
        {
            var b = MapBytes("m-one");
            var a = Announce("m-one", b);
            var plugin = Put(Path.Combine(_plugins, "P", "maps"), "y.ssmap.json", b);
            Assert.Equal(plugin, MapResolver.FindLocal(a, _user, _plugins, Host).FilePath);
            File.Delete(plugin);
            var saved = MapResolver.SaveReceived(_user, a, b);
            Assert.EndsWith(Path.Combine("received", "m-one-" + a.Sha256.Substring(0, 8) + ".ssmap.json"), saved);
            var r = MapResolver.FindLocal(a, _user, _plugins, Host);
            Assert.Equal("received", r.Source);
            Assert.Equal("m-one", r.Doc.Id);
        }

        [Fact]
        public void SameIdDifferentBytesIsNotAMatch()
        {
            var host = MapBytes("m-one", "host version");
            Put(_user, "x.ssmap.json", MapBytes("m-one", "my edit"));
            Assert.Null(MapResolver.FindLocal(Announce("m-one", host), _user, _plugins, Host));
        }

        [Fact]
        public void SameBytesWithAnotherAnnouncedIdIsNotAMatch()
        {
            var b = MapBytes("m-one");
            Put(_user, "x.ssmap.json", b);
            var a = Announce("m-two", b);
            var notes = new List<string>();
            Assert.Null(MapResolver.FindLocal(a, _user, _plugins, Host, notes));
            Assert.Contains(notes, n => n.Contains("differs from the announced"));
        }

        [Fact]
        public void ScannerDoesNotListReceivedMaps()
        {
            var b = MapBytes("m-recv");
            MapResolver.SaveReceived(_user, Announce("m-recv", b), b);
            var scan = MapFileScanner.Scan(_user, _plugins, Host);
            Assert.Empty(scan.Maps);
            Assert.Empty(MapFileScanner.EnumerateMapFiles(_user, _plugins).UserFiles);
        }

        [Fact]
        public void PruneKeepsTheNewestReceivedFiles()
        {
            var dir = MapResolver.ReceivedDir(_user);
            Directory.CreateDirectory(dir);
            var now = DateTime.UtcNow;
            for (int i = 0; i < 25; i++)
            {
                var p = Put(dir, $"m{i:00}-aaaaaaaa.ssmap.json", new byte[] { 1 });
                File.SetLastWriteTimeUtc(p, now.AddMinutes(i));
            }
            Put(dir, "keep.txt", new byte[] { 1 });
            var deleted = MapResolver.PruneReceived(_user, 20);
            Assert.Equal(5, deleted.Count);
            Assert.All(deleted, d => Assert.Matches(@"m0[0-4]-", Path.GetFileName(d)));
            Assert.Equal(20, Directory.GetFiles(dir, "*.ssmap.json").Length);
            Assert.True(File.Exists(Path.Combine(dir, "keep.txt")));
            Assert.Empty(MapResolver.PruneReceived(Path.Combine(_root, "none"), 20));
        }

        [Fact]
        public void EnumerateListsUserThenPluginFiles()
        {
            Put(_user, "b.ssmap.json", MapBytes("m-b"));
            Put(_user, "a.ssmap.json", MapBytes("m-a"));
            Put(_user, "notes.txt", new byte[] { 1 });
            Put(Path.Combine(_plugins, "X", "maps"), "c.ssmap.json", MapBytes("m-c"));
            var list = MapFileScanner.EnumerateMapFiles(_user, _plugins);
            Assert.Equal(new[] { "a.ssmap.json", "b.ssmap.json" }, list.UserFiles.Select(Path.GetFileName).ToArray());
            Assert.Single(list.PluginFiles);
        }
    }
}
