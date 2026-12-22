#pragma warning disable CS1998

using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Cysharp.Threading.Tasks.Linq;
using FluentAssertions;
using Xunit;

namespace NetCoreTests.Linq
{
    public class MergeTest
    {
        [Fact]
        public async Task TwoSource()
        {
            using var aTurn = new SemaphoreSlim(0, 1);
            using var bTurn = new SemaphoreSlim(0, 1);
            var a = CreateSource(aTurn, "A1", "A2");
            var b = CreateSource(bTurn, "B1", "B2", "B3");

            var result = await ReadInOrder(a.Merge(b), aTurn, bTurn, bTurn, aTurn, bTurn);
            result.Should().Equal("A1", "B1", "B2", "A2", "B3");
        }

        [Fact]
        public async Task ThreeSource()
        {
            using var aTurn = new SemaphoreSlim(0, 1);
            using var bTurn = new SemaphoreSlim(0, 1);
            using var cTurn = new SemaphoreSlim(0, 1);
            var a = CreateSource(aTurn, "A1", "A2");
            var b = CreateSource(bTurn, "B1", "B2", "B3");
            var c = CreateSource(cTurn, "C1");

            var result = await ReadInOrder(a.Merge(b, c), cTurn, aTurn, bTurn, bTurn, aTurn, bTurn);
            result.Should().Equal("C1", "A1", "B1", "B2", "A2", "B3");
        }

        static IUniTaskAsyncEnumerable<string> CreateSource(SemaphoreSlim turn, params string[] items)
        {
            return UniTaskAsyncEnumerable.Create<string>(async (writer, _) =>
            {
                await UniTask.SwitchToThreadPool();

                foreach (var item in items)
                {
                    await turn.WaitAsync();
                    await writer.YieldAsync(item);
                }
            });
        }

        static async Task<string[]> ReadInOrder(IUniTaskAsyncEnumerable<string> merged, params SemaphoreSlim[] turns)
        {
            await using var enumerator = merged.GetAsyncEnumerator();
            var result = new string[turns.Length];
            var timeout = TimeSpan.FromSeconds(5);

            for (var i = 0; i < turns.Length; i++)
            {
                // Allow one producer to write only after Merge has requested the next item.
                var next = enumerator.MoveNextAsync();
                turns[i].Release();
                (await next.AsTask().WaitAsync(timeout)).Should().BeTrue();
                result[i] = enumerator.Current;
            }

            (await enumerator.MoveNextAsync().AsTask().WaitAsync(timeout)).Should().BeFalse();
            return result;
        }

        [Fact]
        public async Task Throw()
        {
            var a = UniTaskAsyncEnumerable.Create<string>(async (writer, _) =>
            {
                await writer.YieldAsync("A1");

            });

            var b = UniTaskAsyncEnumerable.Create<string>(async (writer, _) =>
            {
                throw new UniTaskTestException();
            });

            var enumerator = a.Merge(b).GetAsyncEnumerator();
            (await enumerator.MoveNextAsync()).Should().Be(true);
            enumerator.Current.Should().Be("A1");

            await Assert.ThrowsAsync<UniTaskTestException>(async () => await enumerator.MoveNextAsync());
        }

        [Fact]
        public async Task Cancel()
        {
            var cts = new CancellationTokenSource();

            var a = UniTaskAsyncEnumerable.Create<string>(async (writer, _) =>
            {
                await writer.YieldAsync("A1");
            });

            var b = UniTaskAsyncEnumerable.Create<string>(async (writer, _) =>
            {
                await writer.YieldAsync("B1");
            });

            var enumerator = a.Merge(b).GetAsyncEnumerator(cts.Token);
            (await enumerator.MoveNextAsync()).Should().Be(true);
            enumerator.Current.Should().Be("A1");

            cts.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await enumerator.MoveNextAsync());
        }
    }
}