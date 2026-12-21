using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.Clients
{
    /// <summary>One UI-owned script at a time, including work whose caller cancelled.</summary>
    internal sealed class RuffleInvocationQueue : IDisposable
    {
        internal const int MaximumRequests = 32;
        internal const int MaximumCharacters = 16 * 1024 * 1024;
        private readonly Control dispatcher;
        private readonly Action<Exception> terminalFailure;
        private readonly Action<int> sampleDepth;
        private readonly int timeoutMilliseconds;
        private readonly object sync = new object();
        private readonly Queue<Request> pending = new Queue<Request>();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private Request active;
        private bool running, closed;
        private int count, characters;

        internal RuffleInvocationQueue(Control dispatcher, Action<Exception> terminalFailure,
            Action<int> sampleDepth, int timeoutMilliseconds = 15000)
        {
            this.dispatcher = dispatcher;
            this.terminalFailure = terminalFailure;
            this.sampleDepth = sampleDepth;
            this.timeoutMilliseconds = timeoutMilliseconds;
        }

        internal bool IsBusy { get { lock (sync) return count != 0; } }

        internal Task<string> Enqueue(int retainedCharacters, Func<Task<string>> execute,
            Action finished, CancellationToken cancellation)
        {
            if (cancellation.IsCancellationRequested) return Task.FromCanceled<string>(cancellation);
            lock (sync)
            {
                if (closed || dispatcher.IsDisposed || !dispatcher.IsHandleCreated)
                    return Task.FromException<string>(new InvalidOperationException("The Ruffle invocation surface is unavailable."));
                if (retainedCharacters < 0 || count >= MaximumRequests || retainedCharacters > MaximumCharacters - characters)
                    return Task.FromException<string>(new InvalidOperationException("The bounded Ruffle invocation queue is full."));
                var request = new Request(retainedCharacters, execute, finished, cancellation, timeoutMilliseconds);
                pending.Enqueue(request); count++; characters += retainedCharacters; sampleDepth?.Invoke(count);
                if (!running)
                {
                    running = true;
                    try { dispatcher.BeginInvoke(new Action(StartPump)); }
                    catch (InvalidOperationException) { Close(null); }
                }
                return request.Completion.Task;
            }
        }

        private void StartPump()
        {
            // Observe the Task without an async-void callback or a pumping wait.
            PumpAsync().ContinueWith(failed => {
                var observed = failed.Exception;
                Close(new InvalidOperationException("Ruffle invocation dispatch failed."));
            }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }

        private async Task PumpAsync()
        {
            while (true)
            {
                Request request;
                lock (sync)
                {
                    if (closed || pending.Count == 0) { running = false; return; }
                    active = request = pending.Dequeue();
                }
                bool started = false;
                Exception terminal = null;
                try
                {
                    if (request.Age.ElapsedMilliseconds >= timeoutMilliseconds)
                        request.Completion.TrySetException(new TimeoutException("The queued Ruffle callback expired before dispatch."));
                    if (request.Completion.Task.IsCompleted) { Observe(request.Completion.Task); continue; }
                    started = true;
                    Task<string> actual = request.Execute();
                    int remaining = Math.Max(1, timeoutMilliseconds - (int)Math.Min(int.MaxValue, request.Age.ElapsedMilliseconds));
                    using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
                    {
                        await Task.WhenAny(actual, Task.Delay(remaining, deadline.Token));
                        deadline.Cancel();
                    }
                    if (!actual.IsCompleted)
                    {
                        Observe(actual);
                        if (!lifetime.IsCancellationRequested)
                            terminal = new TimeoutException("Ruffle did not complete an issued callback before the safety timeout.");
                    }
                    else
                    {
                        string result = await actual;
                        if (request.TimedOut)
                            terminal = new TimeoutException("Ruffle completed an issued callback after its safety deadline.");
                        else if (!lifetime.IsCancellationRequested)
                            request.Result = result;
                    }
                }
                catch (Exception exception)
                {
                    if (started && request.TimedOut) terminal = new TimeoutException("An issued Ruffle callback exceeded its safety deadline.");
                    request.Completion.TrySetException(exception);
                }
                finally
                {
                    // Only the actual operation (or terminal abandonment) releases the lane.
                    if (started) request.Finished();
                    if (terminal != null)
                    {
                        Close(terminal);
                        terminalFailure?.Invoke(terminal);
                    }
                    lock (sync)
                    {
                        active = null; count--; characters -= request.Characters; sampleDepth?.Invoke(count);
                        if (!closed) request.Completion.TrySetResult(request.Result);
                    }
                    request.Dispose();
                }
                await Task.Yield();
            }
        }

        private static void Observe(Task task)
        {
            task.ContinueWith(failed => { var observed = failed.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private void Close(Exception exception)
        {
            lock (sync)
            {
                if (closed) return;
                closed = true;
                if (active != null) CompleteClosed(active, exception);
                while (pending.Count != 0)
                {
                    Request request = pending.Dequeue(); count--; characters -= request.Characters;
                    CompleteClosed(request, exception); request.Dispose();
                }
                sampleDepth?.Invoke(count);
            }
            lifetime.Cancel();
        }

        private static void CompleteClosed(Request request, Exception exception)
        {
            if (exception == null) request.Completion.TrySetCanceled();
            else request.Completion.TrySetException(exception);
            Observe(request.Completion.Task);
        }

        public void Dispose() { Close(null); }

        private sealed class Request : IDisposable
        {
            internal readonly int Characters;
            internal readonly Func<Task<string>> Execute;
            internal readonly Action Finished;
            internal readonly TaskCompletionSource<string> Completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly Stopwatch Age = Stopwatch.StartNew();
            private readonly CancellationTokenRegistration cancellation;
            private readonly System.Threading.Timer deadline;
            internal string Result;
            internal bool TimedOut => Completion.Task.IsFaulted && Completion.Task.Exception.InnerException is TimeoutException;

            internal Request(int characters, Func<Task<string>> execute, Action finished, CancellationToken token, int timeout)
            {
                Characters = characters; Execute = execute; Finished = finished;
                cancellation = token.Register(() => Completion.TrySetCanceled());
                deadline = new System.Threading.Timer(_ => Completion.TrySetException(
                    new TimeoutException("The Ruffle callback exceeded its admission-to-result deadline.")), null, timeout, Timeout.Infinite);
            }
            public void Dispose() { deadline.Dispose(); cancellation.Dispose(); }
        }
    }
}
