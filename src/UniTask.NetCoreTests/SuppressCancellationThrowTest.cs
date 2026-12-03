using System;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using FluentAssertions;
using Xunit;

namespace NetCoreTests
{
    public class SuppressCancellationThrowTest
    {
        static int PoolSize(Type type)
        {
            foreach (var (t, size) in TaskPool.GetCacheSizeInfo())
            {
                if (t == type)
                {
                    return size;
                }
            }

            return 0;
        }

        [Fact]
        public async Task AlreadySucceededNonGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource.Create();
            var task = source.Task;
            source.TrySetResult();

            (await task.SuppressCancellationThrow()).Should().BeFalse();
            // Returning to the pool resets the core and invalidates the old token.
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task AlreadyCanceledNonGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource.Create();
            var task = source.Task;
            source.TrySetCanceled();

            (await task.SuppressCancellationThrow()).Should().BeTrue();
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task SourceFreeCompletedAndCanceledDoNotThrow()
        {
            (await UniTask.CompletedTask.SuppressCancellationThrow()).Should().BeFalse();
            (await UniTask.FromCanceled().SuppressCancellationThrow()).Should().BeTrue();
        }

        [Fact]
        public async Task AlreadySucceededGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            var task = source.Task;
            source.TrySetResult(42);

            var (isCanceled, result) = await task.SuppressCancellationThrow();
            isCanceled.Should().BeFalse();
            result.Should().Be(42);
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task AlreadyCanceledGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            var task = source.Task;
            source.TrySetCanceled();

            var (isCanceled, result) = await task.SuppressCancellationThrow();
            isCanceled.Should().BeTrue();
            result.Should().Be(default(int));
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task PendingThenSucceededNonGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource.Create();
            var task = source.Task;
            var suppressed = task.SuppressCancellationThrow();

            source.TrySetResult();

            (await suppressed).Should().BeFalse();
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task PendingThenCanceledNonGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource.Create();
            var task = source.Task;
            var suppressed = task.SuppressCancellationThrow();

            source.TrySetCanceled();

            (await suppressed).Should().BeTrue();
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task PendingThenSucceededGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            var task = source.Task;
            var suppressed = task.SuppressCancellationThrow();

            source.TrySetResult(7);

            var (isCanceled, result) = await suppressed;
            isCanceled.Should().BeFalse();
            result.Should().Be(7);
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task PendingThenCanceledGenericConsumesSource()
        {
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            var task = source.Task;
            var suppressed = task.SuppressCancellationThrow();

            source.TrySetCanceled();

            var (isCanceled, result) = await suppressed;
            isCanceled.Should().BeTrue();
            result.Should().Be(default(int));
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public void ForgetOnAlreadyCanceledReturnsSourceToPool()
        {
            var source = AutoResetUniTaskCompletionSource.Create();
            var task = source.Task;
            source.TrySetCanceled();

            task.SuppressCancellationThrow().Forget();

            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public void ForgetOnAlreadyCanceledGenericReturnsSourceToPool()
        {
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            var task = source.Task;
            source.TrySetCanceled();

            task.SuppressCancellationThrow().Forget();

            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task FaultedNonGenericStillThrows()
        {
            var source = AutoResetUniTaskCompletionSource.Create();
            var task = source.Task;
            source.TrySetException(new InvalidOperationException("boom"));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await task.SuppressCancellationThrow());
            ex.Message.Should().Be("boom");
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task FaultedGenericStillThrows()
        {
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            var task = source.Task;
            source.TrySetException(new InvalidOperationException("boom"));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await task.SuppressCancellationThrow());
            ex.Message.Should().Be("boom");
            Assert.Throws<InvalidOperationException>(() => task.Status);
        }

        [Fact]
        public async Task AlreadyCanceledNonGenericReturnsSourceToPool()
        {
            // Ensure the type is registered with the pool.
            var warmup = AutoResetUniTaskCompletionSource.Create();
            warmup.TrySetResult();
            await warmup.Task;

            var before = PoolSize(typeof(AutoResetUniTaskCompletionSource));
            var source = AutoResetUniTaskCompletionSource.Create();
            var afterPop = PoolSize(typeof(AutoResetUniTaskCompletionSource));
            afterPop.Should().Be(before - 1);

            var task = source.Task;
            source.TrySetCanceled();
            (await task.SuppressCancellationThrow()).Should().BeTrue();

            PoolSize(typeof(AutoResetUniTaskCompletionSource)).Should().Be(before);
        }

        [Fact]
        public async Task PendingThenCanceledGenericReturnsSourceToPool()
        {
            var warmup = AutoResetUniTaskCompletionSource<int>.Create();
            warmup.TrySetResult(1);
            await warmup.Task;

            var before = PoolSize(typeof(AutoResetUniTaskCompletionSource<int>));
            var source = AutoResetUniTaskCompletionSource<int>.Create();
            PoolSize(typeof(AutoResetUniTaskCompletionSource<int>)).Should().Be(before - 1);

            var suppressed = source.Task.SuppressCancellationThrow();
            source.TrySetCanceled();
            (await suppressed).IsCanceled.Should().BeTrue();

            PoolSize(typeof(AutoResetUniTaskCompletionSource<int>)).Should().Be(before);
        }
    }
}
