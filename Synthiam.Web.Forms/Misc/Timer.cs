// =============================================================================
// Synthiam.Web.Forms - Timer for Blazor
// =============================================================================

using System;
using System.ComponentModel;

namespace System.Windows.Forms {

  // ---------------------------------------------------------------------------
  // Timer
  // ---------------------------------------------------------------------------
  public class Timer : IComponent, IDisposable {

    private bool _enabled;
    private int _interval = 100;
    private object _tag;
    private System.Threading.Timer _internalTimer;
    private bool _isDisposed;

    public Timer() { }

    public Timer(IContainer container) {
      container?.Add(this);
    }

    // IComponent
    public event EventHandler Disposed;
    public ISite Site { get; set; }

    public bool Enabled {
      get => _enabled;
      set {
        if (_enabled != value) {
          _enabled = value;
          if (_enabled)
            StartInternal();
          else
            StopInternal();
        }
      }
    }

    public int Interval {
      get => _interval;
      set {
        if (value < 1)
          throw new ArgumentOutOfRangeException(nameof(value), "Interval must be greater than zero.");
        _interval = value;
        if (_enabled) {
          StopInternal();
          StartInternal();
        }
      }
    }

    public object Tag {
      get => _tag;
      set => _tag = value;
    }

    public event EventHandler Tick;

    public void Start() {
      Enabled = true;
    }

    public void Stop() {
      Enabled = false;
    }

    /// <summary>1 while a tick is queued or running (WinForms never overlaps WM_TIMER ticks).</summary>
    private int _tickBusy;

    private void StartInternal() {
      StopInternal();
      _internalTimer = new System.Threading.Timer(
        onTimerCallback,
        null,
        _interval,
        _interval);
    }

    private void onTimerCallback(object state) {

      // Coalesce: if the previous tick has not finished, drop this one instead of
      // piling work onto the UI dispatcher (that pile-up makes the app crawl)
      if (System.Threading.Interlocked.CompareExchange(ref _tickBusy, 1, 0) != 0)
        return;

      // WinForms timers tick on the UI thread: run on the Blazor dispatcher so the
      // handler never races the renderer while it reads the control tree
      var invokeAsync = Form._globalBlazorInvokeAsync;

      if (invokeAsync == null) {

        runTick();
        return;
      }

      try {

        invokeAsync(runTick);
      } catch (Exception ex) {

        System.Threading.Volatile.Write(ref _tickBusy, 0);
        Application.RaiseThreadException(ex);
      }
    }

    private void runTick() {

      try {

        if (_enabled && !_isDisposed)
          OnTick(EventArgs.Empty);
      } catch (Exception ex) {

        Application.RaiseThreadException(ex);
      } finally {

        System.Threading.Volatile.Write(ref _tickBusy, 0);
      }
    }

    private void StopInternal() {
      _internalTimer?.Dispose();
      _internalTimer = null;
    }

    protected virtual void OnTick(EventArgs e) {
      Tick?.Invoke(this, e);
    }

    public void Dispose() {
      if (!_isDisposed) {
        _isDisposed = true;
        StopInternal();
        Disposed?.Invoke(this, EventArgs.Empty);
      }
    }
  }
}
