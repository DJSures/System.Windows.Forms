// =============================================================================
// Synthiam.Web.Forms - Per-control Blazor rendering
//
// Every Control is hosted by its own lightweight ControlView component. When a
// control changes, only that control's view re-renders. Parents re-rendering do
// NOT cascade into children unless the child itself is dirty. All pending
// renders for a circuit are coalesced by a RenderScheduler and flushed in a
// single Blazor render batch (one SignalR message), at most once per frame for
// background-thread changes and immediately after UI events.
// =============================================================================

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using BlazorMouseEventArgs = Microsoft.AspNetCore.Components.Web.MouseEventArgs;
using BlazorWheelEventArgs = Microsoft.AspNetCore.Components.Web.WheelEventArgs;
using WinFormsControl = System.Windows.Forms.Control;

namespace Synthiam.Web.Forms.Rendering {

  // ---------------------------------------------------------------------------
  // ControlView - hosts exactly one Control
  // ---------------------------------------------------------------------------
  public sealed class ControlView : IComponent, IHandleEvent, IDisposable {

    private RenderHandle      _renderHandle;
    private RenderScheduler   _scheduler;
    private WinFormsControl   _control;
    private readonly RenderFragment _renderFragment;
    private bool              _hasRendered;
    private bool              _renderEnqueued;
    private volatile bool     _disposed;

    /// <summary>Set by the scheduler while this view sits in its pending list (guarded by the scheduler lock).</summary>
    internal bool _queued;

    /// <summary>The control hosted by this view.</summary>
    [Parameter]
    public WinFormsControl Control { get; set; }

    public ControlView() {

      _renderFragment = buildRenderTree;
    }

    // ═══════════════════════════════════════════════
    // IComponent
    // ═══════════════════════════════════════════════

    public void Attach(RenderHandle renderHandle) {

      _renderHandle = renderHandle;
      _scheduler = RenderScheduler.For(renderHandle.Dispatcher);
    }

    public Task SetParametersAsync(ParameterView parameters) {

      parameters.TryGetValue<WinFormsControl>(nameof(Control), out var control);

      if (!ReferenceEquals(control, _control)) {

        // Detach from the previous control (only if it still points at us)
        if (_control != null && ReferenceEquals(_control._hostView, this))
          _control._hostView = null;

        _control = control;
        Control = control;
        _hasRendered = false;

        if (_control != null)
          _control._hostView = this;
      }

      // A parent re-render only reaches this control when the control itself changed
      if (_control != null && (!_hasRendered || _control._renderDirty))
        enqueueRender();

      return Task.CompletedTask;
    }

    // ═══════════════════════════════════════════════
    // Render requests
    // ═══════════════════════════════════════════════

    /// <summary>
    /// Requests a re-render of this control. Safe to call from any thread;
    /// requests are coalesced and flushed by the scheduler.
    /// </summary>
    internal void RequestRender() {

      if (_disposed)
        return;

      _scheduler?.Enqueue(this);
    }

    /// <summary>Called by the scheduler on the dispatcher thread.</summary>
    internal void RenderFromScheduler() {

      if (_disposed || _control == null)
        return;

      enqueueRender();
    }

    private void enqueueRender() {

      // Already queued in the current Blazor batch: one render is enough
      if (_renderEnqueued)
        return;

      _renderEnqueued = true;

      try {

        _renderHandle.Render(_renderFragment);
      } catch (ObjectDisposedException) {

        // Circuit / renderer is gone - nothing to render into
        _renderEnqueued = false;
      }
    }

    private void buildRenderTree(RenderTreeBuilder builder) {

      _renderEnqueued = false;

      var control = _control;

      if (control == null)
        return;

      // Clear before rendering so changes made during/after this render re-mark the control
      control._renderDirty = false;
      _hasRendered = true;

      int seq = 0;
      control.BuildRenderTree(builder, ref seq);
    }

    // ═══════════════════════════════════════════════
    // IHandleEvent
    // ═══════════════════════════════════════════════

    /// <summary>
    /// Events raised by elements this view rendered land here (the view is the
    /// EventCallback receiver). After the handler runs, the control re-renders
    /// itself (unless it was a high-frequency passive event) and every other
    /// dirty control is flushed into the SAME render batch.
    /// </summary>
    public Task HandleEventAsync(EventCallbackWorkItem callback, object arg) {

      var task = callback.InvokeAsync(arg);

      afterEvent(arg);

      if (task.Status == TaskStatus.RanToCompletion || task.Status == TaskStatus.Canceled)
        return Task.CompletedTask;

      return afterEventAsync(task, arg);
    }

    private async Task afterEventAsync(Task task, object arg) {

      try {

        await task;
      } catch (TaskCanceledException) when (task.IsCanceled) {

        // Cancellation is not an error for UI events
      }

      afterEvent(arg);
    }

    private void afterEvent(object arg) {

      if (_disposed)
        return;

      // Discrete events (click, key, change, focus ...) may mutate internal
      // state without notification, so re-render the owning control like
      // ComponentBase would. Mouse-move style events skip this: if their
      // handler changed anything it went through NotifyStateChanged.
      if (_control != null && !isPassiveEvent(arg)) {

        _control._renderDirty = true;
        enqueueRender();
      }

      _scheduler?.FlushNow();
    }

    private static bool isPassiveEvent(object arg) {

      if (arg is BlazorWheelEventArgs)
        return true;

      if (arg is BlazorMouseEventArgs m) {

        switch (m.Type) {

          case "mousemove":
          case "mouseover":
          case "mouseout":
          case "mouseenter":
          case "mouseleave":
            return true;
        }
      }

      return false;
    }

    // ═══════════════════════════════════════════════
    // IDisposable
    // ═══════════════════════════════════════════════

    public void Dispose() {

      _disposed = true;

      if (_control != null && ReferenceEquals(_control._hostView, this))
        _control._hostView = null;

      _control = null;
    }
  }

  // ---------------------------------------------------------------------------
  // RenderPump - lets the scheduler flush many views in ONE render batch.
  //
  // Rendering the pump starts a Blazor batch; while the pump's (empty) fragment
  // executes, every pending ControlView render is enqueued into that same batch.
  // Place one inside every root host (FormRenderer / UserControlRenderer).
  // ---------------------------------------------------------------------------
  public sealed class RenderPump : IComponent, IDisposable {

    private RenderHandle    _renderHandle;
    private RenderScheduler _scheduler;
    private readonly RenderFragment _renderFragment;

    public RenderPump() {

      _renderFragment = pump;
    }

    public void Attach(RenderHandle renderHandle) {

      _renderHandle = renderHandle;
      _scheduler = RenderScheduler.For(renderHandle.Dispatcher);
      _scheduler.AttachPump(this);
    }

    public Task SetParametersAsync(ParameterView parameters) {

      return Task.CompletedTask;
    }

    /// <summary>Starts (or joins) a render batch that drains all pending views.</summary>
    internal void Pump() {

      _renderHandle.Render(_renderFragment);
    }

    private void pump(RenderTreeBuilder builder) {

      // Produces no output - only enqueues the pending view renders into the current batch
      _scheduler.DrainPending();
    }

    public void Dispose() {

      _scheduler?.DetachPump(this);
    }
  }

  // ---------------------------------------------------------------------------
  // RenderScheduler - one per Blazor dispatcher (i.e. per circuit / renderer)
  // ---------------------------------------------------------------------------
  internal sealed class RenderScheduler {

    private static readonly ConditionalWeakTable<Dispatcher, RenderScheduler> _schedulers =
      new ConditionalWeakTable<Dispatcher, RenderScheduler>();

    /// <summary>Minimum time between background-driven flushes (~60 fps).</summary>
    private const int FRAME_MS = 16;

    private readonly Dispatcher _dispatcher;
    private readonly object     _lock = new object();
    private readonly Action     _flushAction;
    private List<ControlView>   _pending = new List<ControlView>();
    private bool                _flushScheduled;
    private long                _lastFlushTicks;
    private RenderPump          _pump;
    private readonly List<RenderPump> _pumps = new List<RenderPump>();

    private RenderScheduler(Dispatcher dispatcher) {

      _dispatcher = dispatcher;
      _flushAction = FlushNow;
    }

    public static RenderScheduler For(Dispatcher dispatcher) {

      return _schedulers.GetValue(dispatcher, d => new RenderScheduler(d));
    }

    // ═══════════════════════════════════════════════
    // Pump registration
    // ═══════════════════════════════════════════════

    public void AttachPump(RenderPump pump) {

      lock (_lock) {

        _pumps.Add(pump);
        _pump = pump;
      }
    }

    public void DetachPump(RenderPump pump) {

      // Several hosts may share one circuit: fall back to any remaining pump
      lock (_lock) {

        _pumps.Remove(pump);
        _pump = _pumps.Count > 0 ? _pumps[_pumps.Count - 1] : null;
      }
    }

    // ═══════════════════════════════════════════════
    // Enqueue (any thread)
    // ═══════════════════════════════════════════════

    public void Enqueue(ControlView view) {

      bool schedule = false;

      lock (_lock) {

        if (view._queued)
          return;

        view._queued = true;
        _pending.Add(view);

        if (!_flushScheduled) {

          _flushScheduled = true;
          schedule = true;
        }
      }

      if (schedule)
        scheduleFlush();
    }

    private void scheduleFlush() {

      long wait = FRAME_MS - (Environment.TickCount64 - Volatile.Read(ref _lastFlushTicks));

      // Always hop off the current thread: Dispatcher.InvokeAsync runs inline when
      // already on the dispatcher, which would render in the middle of user code.
      if (wait <= 0) {

        ThreadPool.UnsafeQueueUserWorkItem(static s => s.postFlush(), this, preferLocal: false);
      } else {

        Task.Delay((int)wait).ContinueWith(
          static (_, s) => ((RenderScheduler)s).postFlush(),
          this,
          CancellationToken.None,
          TaskContinuationOptions.ExecuteSynchronously,
          TaskScheduler.Default);
      }
    }

    private void postFlush() {

      try {

        _dispatcher.InvokeAsync(_flushAction).ContinueWith(
          static t => { _ = t.Exception; },
          CancellationToken.None,
          TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
          TaskScheduler.Default);
      } catch {

        // Dispatcher unusable (circuit torn down) - allow a later enqueue to retry
        lock (_lock)
          _flushScheduled = false;
      }
    }

    // ═══════════════════════════════════════════════
    // Flush (dispatcher thread only)
    // ═══════════════════════════════════════════════

    /// <summary>Renders every pending view now, in a single batch when a pump is available.</summary>
    public void FlushNow() {

      Volatile.Write(ref _lastFlushTicks, Environment.TickCount64);

      // Nothing waiting: avoid starting an empty render batch
      lock (_lock) {

        if (_pending.Count == 0) {

          _flushScheduled = false;
          return;
        }
      }

      var pump = _pump;

      if (pump != null) {

        try {

          pump.Pump();
          return;
        } catch (ObjectDisposedException) {

          DetachPump(pump);
        }
      }

      DrainPending();
    }

    /// <summary>Enqueues a render for every pending view (dispatcher thread only).</summary>
    internal void DrainPending() {

      List<ControlView> batch;

      lock (_lock) {

        _flushScheduled = false;

        if (_pending.Count == 0)
          return;

        batch = _pending;
        _pending = new List<ControlView>();

        // Clear the queued flags under the lock so later changes re-enqueue
        for (int i = 0; i < batch.Count; i++)
          batch[i]._queued = false;
      }

      for (int i = 0; i < batch.Count; i++) {

        try {

          batch[i].RenderFromScheduler();
        } catch (Exception ex) {

          System.Diagnostics.Debug.WriteLine("Synthiam.Web.Forms render failed: " + ex);
        }
      }
    }
  }
}
