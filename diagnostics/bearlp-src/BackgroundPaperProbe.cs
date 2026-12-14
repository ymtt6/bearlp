using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;

namespace bearlp
{
    /// <summary>Coalesces presentation-only printer probes on one process-wide STA worker.</summary>
    internal sealed class BackgroundPaperProbe : IDisposable
    {
        private static readonly object gate = new object();
        private static readonly LinkedList<BackgroundPaperProbe> waiting = new LinkedList<BackgroundPaperProbe>();
        private static Thread worker;

        private readonly SynchronizationContext uiContext;
        private readonly Action<DriverCheck, Exception> completed;
        private readonly Func<LabelSpec, string, int, DriverCheck> inspector;
        private LinkedListNode<BackgroundPaperProbe> queueNode;
        private Work pending;
        private long generation;
        private bool disposed;

        internal BackgroundPaperProbe(SynchronizationContext uiContext, Action<DriverCheck, Exception> completed)
            : this(uiContext, completed, (snapshot, queue, copies) => PrinterProbe.Inspect(snapshot, queue, copies)) { }

        internal BackgroundPaperProbe(SynchronizationContext uiContext, Action<DriverCheck, Exception> completed,
            Func<LabelSpec, string, int, DriverCheck> inspector)
        {
            this.uiContext = uiContext ?? throw new ArgumentNullException(nameof(uiContext));
            this.completed = completed ?? throw new ArgumentNullException(nameof(completed));
            this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
        }

        /// <summary>The caller supplies a detached snapshot and must not mutate it afterwards.</summary>
        internal void Request(LabelSpec snapshot, string queue, int copies)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (copies < 1) throw new ArgumentOutOfRangeException(nameof(copies));
            lock (gate)
            {
                if (disposed) return;
                pending = new Work(this, ++generation, snapshot, queue ?? "", copies);
                // Replacements keep their FIFO position. An in-flight subscriber rejoins
                // at the tail, so rapid switches cannot starve another open page.
                if (queueNode == null) queueNode = waiting.AddLast(this);
                if (worker == null)
                {
                    worker = new Thread(WorkLoop) { IsBackground = true, Name = "bearlp paper probe" };
                    worker.SetApartmentState(ApartmentState.STA);
                    worker.Start();
                }
                Monitor.Pulse(gate);
            }
        }

        internal void Cancel()
        {
            lock (gate) Invalidate();
        }

        private void Invalidate()
        {
            generation++;
            pending = null;
            if (queueNode != null)
            {
                waiting.Remove(queueNode);
                queueNode = null;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                Invalidate();
            }
            // Native driver calls cannot be cancelled safely. Never Join/abort the worker.
        }

        private static void WorkLoop()
        {
            while (true) Run(TakeNext());
        }

        private static Work TakeNext()
        {
            lock (gate)
            {
                while (waiting.Count == 0) Monitor.Wait(gate);
                BackgroundPaperProbe subscriber = waiting.First.Value;
                waiting.RemoveFirst();
                subscriber.queueNode = null;
                Work work = subscriber.pending;
                subscriber.pending = null;
                return work;
            }
        }

        private static bool IsCurrent(Work work)
        {
            return !work.Subscriber.disposed && work.Subscriber.generation == work.Generation;
        }

        private static void Run(Work work)
        {
            lock (gate) { if (!IsCurrent(work)) return; }
            DriverCheck result = null;
            Exception error = null;
            try { result = work.Subscriber.inspector(work.Snapshot, work.Queue, work.Copies); }
            catch (Exception failure) { error = failure; }

            lock (gate) { if (!IsCurrent(work)) return; }
            try
            {
                work.Subscriber.uiContext.Post(delegate
                {
                    lock (gate) { if (!IsCurrent(work)) return; }
                    // Do not hold the worker lock while touching the UI. The UI owns its
                    // model/key checks; Cancel cannot undo a callback already executing.
                    work.Subscriber.completed(result, error);
                }, null);
            }
            catch (InvalidAsynchronousStateException) { /* The UI context has shut down. */ }
            catch (InvalidOperationException) { /* Its marshaling control has been disposed. */ }
        }

        private sealed class Work
        {
            internal readonly BackgroundPaperProbe Subscriber;
            internal readonly long Generation;
            internal readonly LabelSpec Snapshot;
            internal readonly string Queue;
            internal readonly int Copies;

            internal Work(BackgroundPaperProbe subscriber, long generation, LabelSpec snapshot, string queue, int copies)
            {
                Subscriber = subscriber;
                Generation = generation;
                Snapshot = snapshot;
                Queue = queue;
                Copies = copies;
            }
        }
    }
}
