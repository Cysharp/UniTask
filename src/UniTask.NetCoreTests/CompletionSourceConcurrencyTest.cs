using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Xunit;

namespace NetCoreTests
{
    public class CompletionSourceConcurrencyTest
    {
        [Fact]
        public void OnlyTheWinningSetterCanWriteTheResult()
        {
            Race(() => new UniTaskCompletionSource<int>(),
                (source, value) => source.TrySetResult(value),
                (source, winner) => Assert.Equal(winner, source.Task.GetAwaiter().GetResult()));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OnlyTheWinningSetterCanWriteTheException(bool generic)
        {
            var errors = new[] { new Exception("first"), new Exception("second") };
            Race(() => Create(generic),
                (source, index) => ((IRejectPromise)source).TrySetException(errors[index]),
                (source, winner) => Assert.Same(errors[winner], Assert.Throws<Exception>(() => source.GetResult(0))));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OnlyTheWinningSetterCanWriteTheCancellationToken(bool generic)
        {
            using var first = new CancellationTokenSource();
            using var second = new CancellationTokenSource();
            first.Cancel();
            second.Cancel();
            var tokens = new[] { first.Token, second.Token };
            Race(() => Create(generic),
                (source, index) => ((ICancelPromise)source).TrySetCanceled(tokens[index]),
                (source, winner) => Assert.Equal(tokens[winner],
                    Assert.Throws<OperationCanceledException>(() => source.GetResult(0)).CancellationToken));
        }

        static IUniTaskSource Create(bool generic) =>
            generic ? (IUniTaskSource)new UniTaskCompletionSource<int>() : new UniTaskCompletionSource();

        static void Race<T>(Func<T> create, Func<T, int, bool> trySet, Action<T, int> verify)
            where T : IUniTaskSource
        {
            const int count = 4096;
            var sources = new T[count];
            for (int i = 0; i < count; i++) sources[i] = create();
            var succeeded = new[] { new bool[count], new bool[count] };
            using var start = new Barrier(2);

            void Write(int writer)
            {
                for (int i = 0; i < count; i++)
                {
                    if (!start.SignalAndWait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                    succeeded[writer][i] = trySet(sources[i], writer);
                }
            }

            var other = Task.Factory.StartNew(() => Write(1), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Write(0);
            other.GetAwaiter().GetResult();
            for (int i = 0; i < count; i++)
            {
                Assert.NotEqual(succeeded[0][i], succeeded[1][i]);
                verify(sources[i], succeeded[0][i] ? 0 : 1);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ContinuationDoesNotBlockRegistrationOnAnotherThread(bool generic, bool completeFirst)
        {
            var source = Create(generic);
            void Complete()
            {
                if (generic) Assert.True(((UniTaskCompletionSource<int>)source).TrySetResult(42));
                else Assert.True(((UniTaskCompletionSource)source).TrySetResult());
            }

            if (completeFirst) Complete();
            bool registeredBeforeReturn = false;
            int calls = 0;
            source.OnCompleted(_ =>
            {
                var other = Task.Factory.StartNew(
                    () => source.OnCompleted(state => Interlocked.Increment(ref calls), null, 0),
                    CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                registeredBeforeReturn = other.Wait(TimeSpan.FromSeconds(2));
            }, null, 0);
            if (!completeFirst) Complete();

            Assert.True(registeredBeforeReturn);
            Assert.Equal(1, calls);
            source.GetResult(0);
        }
    }
}
