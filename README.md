# System.Windows.Forms → Web (Synthiam.Web.Forms)

**Run your existing WinForms application in the browser — unmodified.**

This project is a drop-in reimplementation of the `System.Windows.Forms` API that renders to HTML instead of Win32. It translates WinForms controls into DOM elements through Blazor's `RenderTreeBuilder`, letting you take a desktop WinForms app and host it as a [Blazor](https://learn.microsoft.com/aspnet/core/blazor/) (Server, WebAssembly, or MAUI Blazor Hybrid) application with little to no source changes.

Your forms, controls, event handlers, layout, docking, anchoring, dialogs, and menus keep working — they just render as HTML/CSS and dispatch browser events back into your existing C# event handlers.

---

## How it works

The library is built around the original WinForms object model, but every control knows how to emit itself as HTML:

```
Your WinForms code  ─►  System.Windows.Forms API  ─►  RenderTreeBuilder  ─►  DOM
   (Button, Form,         (this library, same             (Blazor)          (browser)
    event handlers)        namespace & API surface)
```

Key design points:

- **Same namespace, same API.** All public types live in the `System.Windows.Forms` namespace and mirror the real framework's surface (`Control`, `Form`, `Button`, `TextBox`, `Application`, etc.). Your code's `using System.Windows.Forms;` resolves to this library instead of the desktop one — so most apps compile without edits.
- **Controls render themselves.** `Control.BuildRenderTree(RenderTreeBuilder, ref int seq)` is the heart of the engine. Each control overrides `GetHtmlTag()`, `GetCssClasses()`, `BuildCssStyle()`, `RenderContent()`, and `AddEventAttributes()` to produce its markup. A `Button` becomes a `<button>`, a `TextBox` becomes an `<input>`, a `Panel` becomes a `<div>`, and so on.
- **WinForms layout mapped to CSS.** Absolute positioning (`Location`/`Size`) becomes `position:absolute; left/top/width/height`. `Dock` is mapped onto a flexbox container model (Top/Bottom/Left/Right/Fill). `Anchor`, `Padding`, `Margin`, `MinimumSize`/`MaximumSize`, colors, and fonts all translate to inline CSS.
- **Browser events flow back into your handlers.** DOM events (`onclick`, `onmousedown`, `onkeydown`, `onfocus`, `onwheel`, …) are wired up via Blazor `EventCallback`s, translated back into WinForms `MouseEventArgs`/`KeyEventArgs`/etc. (including button mapping, key-code mapping, and modifier keys), and routed to the usual `OnClick`, `OnMouseMove`, `OnKeyDown`, … overrides and public events.
- **Efficient re-rendering.** Property setters call `NotifyStateChanged()`, which walks up to the host component and requests a re-render. Renders are throttled to ~60 fps. Computed `class`/`style` strings are cached (and invalidated only when a relevant property changes) so Blazor's diff sees stable references and does minimal DOM work. `BringToFront()`/`SendToBack()` use `z-index` rather than reordering the DOM.
- **Threading compatibility.** `InvokeRequired`, `Invoke`, and `BeginInvoke` are implemented on top of Blazor's `InvokeAsync`, so background-thread UI updates work the way WinForms code expects.

### Rendering host components

Three Razor components bridge your forms into the Blazor render tree:

| Component | Purpose |
|-----------|---------|
| `FormRenderer.razor` | Hosts a top-level `Form`. Renders the form, its modal dialog stack (`ShowDialog`), and pending `MessageBox` overlays. Wires up the Blazor receiver, `InvokeAsync`, render throttling, and fires `Load`/`Shown`. |
| `ModalDialogRenderer.razor` | Renders modal `Form` dialogs as centered overlays with a title bar and close button. |
| `UserControlRenderer.razor` | Hosts a standalone `UserControl` (embed a single WinForms UserControl anywhere in a Blazor page). |

### JavaScript interop

`wwwroot/synthiam-web-forms.js` provides the browser-side glue that has no pure-C# equivalent:

- Clipboard read/write (`Clipboard`)
- File open dialogs via `<input type="file">` and file downloads (`OpenFileDialog`/`SaveFileDialog`)
- Native `MessageBox` fallback via `alert`/`confirm`
- Color picker via `<input type="color">` (`ColorDialog`)
- `SplitContainer` splitter drag handling
- Context-menu positioning, focus/blur, scroll-into-view, element measurement, printing, and drag-and-drop

`wwwroot/synthiam-web-forms.css` provides the baseline look-and-feel for the translated controls.

---

## Supported controls & features

This is a broad reimplementation, not a handful of stubs. Highlights:

**Core**
- `Control` (full property/event/layout/rendering base), `ContainerControl`, `UserControl`, `Form`

**Common controls**
- `Button`, `Label`, `LinkLabel`, `CheckBox`, `RadioButton`
- `TextBox`, `TextBoxBase`, `RichTextBox`, `NumericUpDown`
- `ComboBox`, `ListBox`, `CheckedListBox`, `ListView`, `TreeView`
- `DataGridView`, `ProgressBar`, `TrackBar`, `PictureBox`, `WebBrowser`

**Containers & layout**
- `Panel`, `GroupBox`, `FlowLayoutPanel`, `TableLayoutPanel`, `SplitContainer`, `TabControl`
- Full `Dock` / `Anchor` / `Padding` / `Margin` / `MinimumSize` / `MaximumSize` support

**Menus & toolbars**
- `MenuStrip`, `ContextMenuStrip`, `ToolStrip`, `StatusStrip`, `ToolStripItem`, `ToolStripMenuItem`

**Dialogs**
- `MessageBox`, `OpenFileDialog`/`SaveFileDialog` (`FileDialog`), `ColorDialog`, `FontDialog`, `PrintDialog`, `CommonDialog`

**Drawing (`System.Drawing` surface)**
- `Color` (with CSS conversion), `Graphics`, `Image`/`Bitmap` (rendered as data URIs), `Font`, `Padding`, plus the related enums and types

**Misc / infrastructure**
- `Application`, `Timer`, `ToolTip`, `Cursor`/`Cursors`, `Clipboard`, `Screen`, `SendKeys`, `Help`, `VisualStyles`
- Full WinForms event surface (mouse, keyboard, focus, drag/drop, layout, lifecycle)
- Accessibility attributes (`AccessibleName`/`AccessibleDescription` → ARIA), right-to-left support

> Some browser-impossible operations (e.g. true system suspend, real window handles, GDI bitmap capture) are intentionally no-ops or stubs. They keep your code compiling and running without throwing.

---

## Requirements

- **.NET 10** (`net10.0`)
- An ASP.NET Core / Blazor host (`Microsoft.AspNetCore.App` framework reference)
- NuGet packages: `Microsoft.AspNetCore.Components.Web` (10.x), `System.Drawing.Common` (10.x)

---

## Getting started

### 1. Create a Blazor host

Create a Blazor Server, Blazor WebAssembly, or MAUI Blazor Hybrid app to host your forms.

### 2. Reference this project

Add a reference to `Synthiam.Web.Forms` and **remove the reference to the desktop `System.Windows.Forms`** (you do not need `<UseWindowsForms>true</UseWindowsForms>`). Because this library declares its types in the `System.Windows.Forms` namespace, your existing `using System.Windows.Forms;` statements now resolve here.

### 3. Include the static assets

Reference the bundled JS/CSS from your host page (`_Host.cshtml` / `index.html` / `App.razor`):

```html
<link href="_content/Synthiam.Web.Forms/synthiam-web-forms.css" rel="stylesheet" />
<script src="_content/Synthiam.Web.Forms/synthiam-web-forms.js"></script>
```

### 4. Render a form

Drop your existing `Form` into a Blazor page using the `FormRenderer` component:

```razor
@page "/"
@using Synthiam.Web.Forms.Rendering

<FormRenderer Form="_form" />

@code {
    private MyMainForm _form = new MyMainForm();
}
```

Your `MyMainForm` — designer code, control declarations, event handlers, and all — stays exactly as it was in the desktop project.

To embed a single user control instead of a whole form, use `UserControlRenderer`:

```razor
<UserControlRenderer UserControl="_myControl" />
```

---

## Complete worked example

Below is an end-to-end example: a small WinForms form with controls and event handlers, hosted inside a Blazor Server app. The form code is ordinary WinForms — the only "web" part is the one-line `<FormRenderer>` that hosts it.

### 1. Create the host project

```bash
dotnet new blazorserver -n MyWebFormsApp
cd MyWebFormsApp
```

Add a project (or package) reference to `Synthiam.Web.Forms`:

```xml
<!-- MyWebFormsApp.csproj -->
<ItemGroup>
  <ProjectReference Include="..\Synthiam.Web.Forms\Synthiam.Web.Forms.csproj" />
</ItemGroup>
```

### 2. Include the static assets

In `Pages/_Host.cshtml` (Blazor Server) add the bundled CSS/JS:

```html
<head>
    ...
    <link href="_content/Synthiam.Web.Forms/synthiam-web-forms.css" rel="stylesheet" />
</head>
<body>
    ...
    <script src="_content/Synthiam.Web.Forms/synthiam-web-forms.js"></script>
    <script src="_framework/blazor.server.js"></script>
</body>
```

### 3. Write a WinForms form (plain C#)

This is exactly the kind of code you'd write in a desktop WinForms project — controls, layout, and event handlers. Note the `using System.Windows.Forms;` resolves to **this** library.

```csharp
// CounterForm.cs
using System;
using System.Drawing;
using System.Windows.Forms;

public class CounterForm : Form {

  private Label   _display;
  private Button  _increment;
  private Button  _reset;
  private TextBox _name;

  private int _count;

  public CounterForm() {

    Text = "Counter Demo";
    Size = new Size(360, 220);
    BackColor = Color.WhiteSmoke;

    // Name input
    var nameLabel = new Label {
      Text = "Your name:",
      Location = new Point(20, 20),
      Size = new Size(80, 23)
    };

    _name = new TextBox {
      Location = new Point(110, 18),
      Size = new Size(210, 23)
    };
    _name.TextChanged += (s, e) => updateDisplay();

    // Counter display
    _display = new Label {
      Location = new Point(20, 60),
      Size = new Size(300, 30),
      Font = new Font("Segoe UI", 12f, FontStyle.Bold)
    };

    // Buttons
    _increment = new Button {
      Text = "Increment",
      Location = new Point(20, 110),
      Size = new Size(140, 32)
    };
    _increment.Click += onIncrementClick;

    _reset = new Button {
      Text = "Reset",
      Location = new Point(180, 110),
      Size = new Size(140, 32)
    };
    _reset.Click += onResetClick;

    Controls.Add(nameLabel);
    Controls.Add(_name);
    Controls.Add(_display);
    Controls.Add(_increment);
    Controls.Add(_reset);

    updateDisplay();
  }

  private void onIncrementClick(object sender, EventArgs e) {

    _count++;
    updateDisplay();
  }

  private void onResetClick(object sender, EventArgs e) {

    if (MessageBox.Show("Reset the counter?", "Confirm",
                        MessageBoxButtons.YesNo) == DialogResult.Yes) {

      _count = 0;
      updateDisplay();
    }
  }

  private void updateDisplay() {

    var who = string.IsNullOrWhiteSpace(_name.Text) ? "Friend" : _name.Text;
    _display.Text = $"{who}, count = {_count}";
  }
}
```

### 4. Host the form in a Blazor page

```razor
@* Pages/Index.razor *@
@page "/"
@using Synthiam.Web.Forms.Rendering

<h1>My WinForms app, in the browser</h1>

<div style="width:400px; height:260px; border:1px solid #ccc;">
    <FormRenderer Form="_form" />
</div>

@code {
    private CounterForm _form = new CounterForm();
}
```

### 5. Run it

```bash
dotnet run
```

Open the served URL. You get a working form: typing in the textbox updates the label live, **Increment** raises the count through your `Click` handler, and **Reset** pops a `MessageBox` confirmation — all driven by the same C# event handlers you'd use on the desktop.

> **Tip — migrating an existing app:** point your Blazor host at your existing WinForms project, remove the desktop `System.Windows.Forms` reference, add `Synthiam.Web.Forms`, and render your main form with `<FormRenderer Form="..." />`. `Program.Main`'s `Application.Run(new MainForm())` is replaced by hosting `MainForm` in a page; `Application.Run` itself is a harmless no-op here.

---

## Quick reference

A minimal page that hosts a form is all you need:

```razor
@using Synthiam.Web.Forms.Rendering
<FormRenderer Form="_form" />
@code { private MyForm _form = new MyForm(); }
```

### Dialogs in a browser

WinForms `ShowDialog()` blocks the calling thread, which a browser cannot do. Modal forms are pushed onto a modal stack and rendered as overlays; subscribe to the form's `DialogCompleted` event (or read `DialogResult` after it closes) to react to the result asynchronously. `MessageBox.Show(...)` renders as an in-page overlay (and can fall back to the browser's native dialogs via JS interop).

---

## Project layout

```
Synthiam.Web.Forms/
├── Control.cs               Base control: properties, events, layout, HTML rendering, event translation
├── ContainerControl.cs      Container base
├── Form.cs                  Form, modal stack, dialog lifecycle
├── UserControl.cs
├── ControlCollection.cs
├── Controls/                Button, TextBox, ComboBox, ListView, TreeView, DataGridView, …
├── Containers/              Panel, GroupBox, FlowLayoutPanel, TableLayoutPanel, SplitContainer, TabControl
├── Menus/                   MenuStrip, ContextMenuStrip, ToolStrip, StatusStrip, ToolStripItem(s)
├── Dialogs/                 MessageBox, FileDialog, ColorDialog, FontDialog, PrintDialog
├── Drawing/                 Color, Graphics, Image, Font, enums (System.Drawing surface)
├── Misc/                    Application, Timer, ToolTip, Cursor, Clipboard, Screen, SendKeys, …
├── ComponentModel/          Supporting component-model types
├── Rendering/               FormRenderer, ModalDialogRenderer, UserControlRenderer (Razor host components)
├── wwwroot/
│   ├── synthiam-web-forms.css   Baseline control styling
│   └── synthiam-web-forms.js    Browser interop (clipboard, file/color dialogs, splitter, drag/drop, …)
├── Enums.cs / EventArgs.cs / UserControl.cs / …
└── Synthiam.Web.Forms.csproj
```

---

## Notes & limitations

- The library targets **API and behavior compatibility**, not pixel-perfect Win32 fidelity. Controls are styled to resemble classic WinForms but ultimately render as themeable HTML/CSS.
- Operations with no browser equivalent (P/Invoke, raw `Handle`/`HWND`, GDI device contexts, `DrawToBitmap`, system power state, etc.) are stubbed so code compiles and runs without exceptions — but they don't do the native thing.
- Synchronous modal dialogs become asynchronous overlays (see **Dialogs in a browser** above).
- Custom `OnPaint` GDI+ drawing is supported only to the extent the `Graphics` surface is implemented; complex owner-draw code may need review.

---

## License

See [LICENSE](LICENSE).
