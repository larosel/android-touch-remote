using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace AndroidTouchRemote;

internal sealed class ShortcutEntryDialog : Form
{
	private sealed record ActionOption(byte Code)
	{
		public override string ToString()
		{
			return Bindings.ActionLabel(Code);
		}
	}

	private readonly CheckBox ctrl = new CheckBox
	{
		AutoSize = true,
		Text = "Ctrl"
	};

	private readonly CheckBox alt = new CheckBox
	{
		AutoSize = true,
		Text = "Alt"
	};

	private readonly CheckBox shift = new CheckBox
	{
		AutoSize = true,
		Text = "Shift"
	};

	private readonly ComboBox key = new ComboBox
	{
		Dock = DockStyle.Fill,
		DropDownStyle = ComboBoxStyle.DropDownList,
		AccessibleName = "키"
	};

	private readonly ComboBox action = new ComboBox
	{
		Dock = DockStyle.Fill,
		DropDownStyle = ComboBoxStyle.DropDownList,
		AccessibleName = "동작"
	};

	private readonly NumericUpDown x = Axis();

	private readonly NumericUpDown y = Axis();

	private readonly Label positionHelp = new Label
	{
		AutoSize = true,
		Text = "좌측 상단이 (0%, 0%), 우측 하단이 (100%, 100%)입니다."
	};

	private readonly Label problem = new Label
	{
		AutoSize = true,
		ForeColor = Color.Firebrick,
		Visible = false
	};

	private readonly Panel scrollBody = new Panel
	{
		Dock = DockStyle.Fill,
		AutoScroll = true,
		Margin = Padding.Empty,
		TabStop = false
	};

	private readonly TableLayoutPanel table = new TableLayoutPanel
	{
		ColumnCount = 2,
		RowCount = 6,
		Dock = DockStyle.Top,
		AutoSize = true,
		AutoSizeMode = AutoSizeMode.GrowAndShrink,
		Padding = new Padding(12),
		Margin = Padding.Empty
	};

	private readonly FlowLayoutPanel footer = new FlowLayoutPanel
	{
		Dock = DockStyle.Fill,
		AutoSize = true,
		AutoSizeMode = AutoSizeMode.GrowAndShrink,
		WrapContents = true,
		FlowDirection = FlowDirection.RightToLeft,
		Padding = new Padding(12, 6, 12, 10),
		Margin = Padding.Empty
	};

	public Binding Value { get; private set; }

	private static NumericUpDown Axis()
	{
		return new NumericUpDown
		{
			Minimum = 0m,
			Maximum = 100m,
			DecimalPlaces = 2,
			Increment = 1m,
			Width = 88
		};
	}

	public ShortcutEntryDialog(Binding? current)
	{
		Text = ((!current.HasValue) ? "단축키 추가" : "단축키 편집");
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(560, 340);
		base.FormBorderStyle = FormBorderStyle.Sizable;
		base.MinimizeBox = false;
		base.MaximizeBox = false;
		base.ShowInTaskbar = false;
		base.StartPosition = FormStartPosition.CenterParent;
		table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
		table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		for (int i = 0; i < table.RowCount; i++)
		{
			table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		}
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			Dock = DockStyle.Fill,
			WrapContents = true
		};
		flowLayoutPanel.Controls.AddRange(new Control[3] { ctrl, alt, shift });
		table.Controls.Add(new Label
		{
			AutoSize = true,
			Text = "조합"
		}, 0, 0);
		table.Controls.Add(flowLayoutPanel, 1, 0);
		table.Controls.Add(new Label
		{
			AutoSize = true,
			Text = "키"
		}, 0, 1);
		table.Controls.Add(key, 1, 1);
		table.Controls.Add(new Label
		{
			AutoSize = true,
			Text = "동작"
		}, 0, 2);
		table.Controls.Add(action, 1, 2);
		ComboBox.ObjectCollection items = key.Items;
		object[] keys = Hotkeys.Keys;
		object[] items2 = keys;
		items.AddRange(items2);
		ActionOption[] array = (from num in Enumerable.Range(2, 9)
			select new ActionOption((byte)num)).ToArray();
		ComboBox.ObjectCollection items3 = action.Items;
		keys = array;
		items2 = keys;
		items3.AddRange(items2);
		FlowLayoutPanel flowLayoutPanel2 = new FlowLayoutPanel
		{
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			Dock = DockStyle.Fill,
			WrapContents = true
		};
		x.AccessibleName = "X 좌표 (%)";
		y.AccessibleName = "Y 좌표 (%)";
		flowLayoutPanel2.Controls.AddRange(new Control[4]
		{
			new Label
			{
				AutoSize = true,
				Text = "X (%)",
				Anchor = AnchorStyles.Left
			},
			x,
			new Label
			{
				AutoSize = true,
				Text = "Y (%)",
				Anchor = AnchorStyles.Left
			},
			y
		});
		table.Controls.Add(new Label
		{
			AutoSize = true,
			Text = "좌표"
		}, 0, 3);
		table.Controls.Add(flowLayoutPanel2, 1, 3);
		table.Controls.Add(positionHelp, 1, 4);
		table.Controls.Add(problem, 0, 5);
		table.SetColumnSpan(problem, 2);
		Button button = new Button
		{
			AutoSize = true,
			Text = "확인"
		};
		Button button2 = new Button
		{
			AutoSize = true,
			Text = "취소",
			DialogResult = DialogResult.Cancel
		};
		button.Click += delegate
		{
			Accept();
		};
		footer.Controls.AddRange(new Control[2] { button2, button });
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			ColumnCount = 1,
			RowCount = 2,
			Dock = DockStyle.Fill,
			Margin = Padding.Empty
		};
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		scrollBody.Controls.Add(table);
		scrollBody.ClientSizeChanged += delegate
		{
			WrapHintsToViewport();
		};
		tableLayoutPanel.Controls.Add(scrollBody, 0, 0);
		tableLayoutPanel.Controls.Add(footer, 0, 1);
		base.Controls.Add(tableLayoutPanel);
		base.AcceptButton = button;
		base.CancelButton = button2;
		Binding binding = current ?? new Binding(new Hotkey(3u, 0u), 6);
		ctrl.Checked = (binding.Shortcut.Modifiers & 2) != 0;
		alt.Checked = (binding.Shortcut.Modifiers & 1) != 0;
		shift.Checked = (binding.Shortcut.Modifiers & 4) != 0;
		key.SelectedItem = Hotkeys.Keys.FirstOrDefault((Hotkeys.KeyOption k) => k.Code == binding.Shortcut.Key);
		action.SelectedItem = array.FirstOrDefault((ActionOption a) => a.Code == binding.Action);
		x.Value = (decimal)binding.X / 100m;
		y.Value = (decimal)binding.Y / 100m;
		action.SelectedIndexChanged += delegate
		{
			UpdateAxis();
		};
		UpdateAxis();
	}

	protected override void OnLoad(EventArgs e)
	{
		base.OnLoad(e);
		FitToWorkArea(firstLoad: true);
	}

	protected override void OnDpiChanged(DpiChangedEventArgs e)
	{
		base.OnDpiChanged(e);
		if (!base.IsHandleCreated || base.IsDisposed)
		{
			return;
		}
		BeginInvoke(delegate
		{
			if (!base.IsDisposed)
			{
				FitToWorkArea(firstLoad: false);
			}
		});
	}

	private void WrapHintsToViewport()
	{
		int num = scrollBody.ClientSize.Width - table.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth;
		int num2 = EditorLayoutMetrics.Scale(72, base.DeviceDpi);
		int width = Math.Max(1, num - num2);
		Size size = new Size(width, 0);
		Size size2 = new Size(Math.Max(1, num - problem.Margin.Horizontal), 0);
		if (positionHelp.MaximumSize != size)
		{
			positionHelp.MaximumSize = size;
		}
		if (problem.MaximumSize != size2)
		{
			problem.MaximumSize = size2;
		}
	}

	private void FitToWorkArea(bool firstLoad)
	{
		Screen screen = Screen.FromControl(firstLoad ? (base.Owner ?? this) : this);
		Size windowChrome = new Size(base.Width - base.ClientSize.Width, base.Height - base.ClientSize.Height);
		Size available = EditorLayoutMetrics.AvailableClient(screen.WorkingArea.Size, windowChrome, base.DeviceDpi);
		int num = Math.Clamp(firstLoad ? EditorLayoutMetrics.Scale(560, base.DeviceDpi) : base.ClientSize.Width, Math.Min(available.Width, EditorLayoutMetrics.Scale(365, base.DeviceDpi)), available.Width);
		MinimumSize = Size.Empty;
		if (base.ClientSize.Width != num)
		{
			base.ClientSize = new Size(num, Math.Min(base.ClientSize.Height, available.Height));
		}
		PerformLayout();
		WrapHintsToViewport();
		Size preferredSize = table.GetPreferredSize(new Size(num, 0));
		Size preferredSize2 = footer.GetPreferredSize(new Size(num, 0));
		(Size, Size) tuple = EditorLayoutMetrics.EditorSize(available, preferredSize, preferredSize2, base.DeviceDpi, firstLoad ? ((Size?)null) : new Size?(base.ClientSize));
		base.ClientSize = tuple.Item1;
		MinimumSize = new Size(tuple.Item2.Width + windowChrome.Width, tuple.Item2.Height + windowChrome.Height);
		WrapHintsToViewport();
	}

	private void UpdateAxis()
	{
		byte b = (action.SelectedItem as ActionOption)?.Code ?? 0;
		NumericUpDown numericUpDown = x;
		bool flag = (y.Enabled = b == 6);
		bool enabled = flag;
		numericUpDown.Enabled = enabled;
		Label label = positionHelp;
		string text;
		switch (b)
		{
		case 6:
			text = "좌측 상단 (0%, 0%), 우측 하단 (100%, 100%)입니다.";
			break;
		case 7:
		case 8:
		case 9:
		case 10:
			text = "이 포인트를 한 번 터치합니다: " + new Binding(default(Hotkey), b).PositionLabel;
			break;
		case 0:
			text = "안드로이드 기기에 좌표를 저장했던 이전 탭입니다. 이제 PC에서 동작과 좌표를 지정하세요.";
			break;
		default:
			text = "이 동작에는 별도의 좌표를 지정하지 않습니다.";
			break;
		}
		label.Text = text;
	}

	private void Accept()
	{
		uint modifiers = (uint)(ctrl.Checked ? 2 : 0) | (alt.Checked ? 1u : 0u) | (uint)(shift.Checked ? 4 : 0);
		Hotkey shortcut = new Hotkey(modifiers, (key.SelectedItem as Hotkeys.KeyOption)?.Code ?? 0);
		byte b = (action.SelectedItem as ActionOption)?.Code ?? 0;
		Binding binding = new Binding(shortcut, b, decimal.ToInt32(x.Value * 100m), decimal.ToInt32(y.Value * 100m));
		string text = ((!binding.IsDispatchable) ? "동작을 선택하세요." : Bindings.Validate(new Binding[1] { binding }));
		if (text != null)
		{
			problem.Text = text;
			problem.Visible = true;
			scrollBody.PerformLayout();
			scrollBody.ScrollControlIntoView(problem);
		}
		else
		{
			Value = binding;
			base.DialogResult = DialogResult.OK;
			Close();
		}
	}
}
