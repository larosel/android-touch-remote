using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AndroidTouchRemote;

internal sealed class ShortcutDialog : Form
{
	private readonly List<Binding> bindings;

	private readonly ListView list = new ListView
	{
		Dock = DockStyle.Fill,
		View = View.Details,
		FullRowSelect = true,
		MultiSelect = false,
		HideSelection = false,
		ShowItemToolTips = true,
		AccessibleName = "단축키 목록"
	};

	private readonly Label problem = new Label
	{
		AutoSize = true,
		ForeColor = Color.Firebrick,
		Dock = DockStyle.Fill,
		Visible = false
	};

	private readonly Label help = new Label
	{
		AutoSize = true,
		Text = "조합키 없이 키 하나만 지정할 수 있습니다. 같은 동작을 여러 키에 지정할 수 있습니다."
	};

	private readonly Button edit = new Button
	{
		AutoSize = true,
		Text = "편집",
		Enabled = false
	};

	private readonly Button remove = new Button
	{
		AutoSize = true,
		Text = "삭제",
		Enabled = false
	};

	private readonly Button add = new Button
	{
		AutoSize = true,
		Text = "추가"
	};

	private readonly Func<Binding[], string?> save;

	private int Selected
	{
		get
		{
			if (list.SelectedIndices.Count != 1)
			{
				return -1;
			}
			return list.SelectedIndices[0];
		}
	}

	public ShortcutDialog(Binding[] current, Func<Binding[], string?> save)
	{
		int num = current.Length;
		List<Binding> list = new List<Binding>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<Binding> span = CollectionsMarshal.AsSpan(list);
		int num2 = 0;
		ReadOnlySpan<Binding> readOnlySpan = new ReadOnlySpan<Binding>(current);
		readOnlySpan.CopyTo(span.Slice(num2, readOnlySpan.Length));
		num2 += readOnlySpan.Length;
		bindings = list;
		this.save = save;
		Text = "전역 단축키 설정";
		base.AutoScaleDimensions = new SizeF(96f, 96f);
		base.AutoScaleMode = AutoScaleMode.Dpi;
		base.ClientSize = new Size(860, 560);
		base.FormBorderStyle = FormBorderStyle.Sizable;
		base.MinimizeBox = false;
		base.MaximizeBox = false;
		base.ShowInTaskbar = false;
		base.StartPosition = FormStartPosition.CenterParent;
		this.list.Columns.Add("전역 단축키", 300);
		this.list.Columns.Add("동작", 260);
		this.list.Columns.Add("좌표 X · Y", 180);
		this.list.ClientSizeChanged += delegate
		{
			ReflowList();
		};
		this.list.SelectedIndexChanged += delegate
		{
			RefreshButtons();
		};
		this.list.DoubleClick += delegate
		{
			EditSelected();
		};
		TableLayoutPanel tableLayoutPanel = new TableLayoutPanel
		{
			ColumnCount = 1,
			RowCount = 5,
			Dock = DockStyle.Fill,
			Padding = new Padding(12)
		};
		tableLayoutPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
		tableLayoutPanel.Controls.Add(help, 0, 0);
		tableLayoutPanel.Controls.Add(this.list, 0, 1);
		FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
		{
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			Dock = DockStyle.Fill,
			WrapContents = true
		};
		add.Click += delegate
		{
			Add();
		};
		edit.Click += delegate
		{
			EditSelected();
		};
		remove.Click += delegate
		{
			RemoveSelected();
		};
		flowLayoutPanel.Controls.AddRange(new Control[3] { add, edit, remove });
		tableLayoutPanel.Controls.Add(flowLayoutPanel, 0, 2);
		tableLayoutPanel.Controls.Add(problem, 0, 3);
		FlowLayoutPanel flowLayoutPanel2 = new FlowLayoutPanel
		{
			Dock = DockStyle.Fill,
			AutoSize = true,
			AutoSizeMode = AutoSizeMode.GrowAndShrink,
			WrapContents = true
		};
		Button button = new Button
		{
			AutoSize = true,
			Text = "저장"
		};
		Button button2 = new Button
		{
			AutoSize = true,
			Text = "취소",
			DialogResult = DialogResult.Cancel
		};
		Button button3 = new Button
		{
			AutoSize = true,
			Text = "전체 지우기"
		};
		button.Click += delegate
		{
			Apply();
		};
		button3.Click += delegate
		{
			bindings.Clear();
			RefreshList();
		};
		flowLayoutPanel2.Controls.AddRange(new Control[3] { button, button2, button3 });
		tableLayoutPanel.Controls.Add(flowLayoutPanel2, 0, 4);
		base.Controls.Add(tableLayoutPanel);
		base.CancelButton = button2;
		RefreshList();
	}

	protected override void OnLoad(EventArgs e)
	{
		base.OnLoad(e);
		FitListToWorkArea(firstLoad: true);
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
				FitListToWorkArea(firstLoad: false);
			}
		});
	}

	private void FitListToWorkArea(bool firstLoad)
	{
		Screen screen = Screen.FromControl(firstLoad ? (base.Owner ?? this) : this);
		Size windowChrome = new Size(base.Width - base.ClientSize.Width, base.Height - base.ClientSize.Height);
		(Size, Size) tuple = ListLayoutMetrics.Fit(EditorLayoutMetrics.AvailableClient(screen.WorkingArea.Size, windowChrome, base.DeviceDpi), base.DeviceDpi, firstLoad ? ((Size?)null) : new Size?(base.ClientSize));
		MinimumSize = Size.Empty;
		base.ClientSize = tuple.Item1;
		MinimumSize = new Size(tuple.Item2.Width + windowChrome.Width, tuple.Item2.Height + windowChrome.Height);
		ReflowList();
	}

	private void ReflowList()
	{
		if (list.Columns.Count == 3 && !base.IsDisposed && list.ClientSize.Width > 0)
		{
			int scrollGutter = SystemInformation.VerticalScrollBarWidth + EditorLayoutMetrics.Scale(6, base.DeviceDpi);
			(int, int, int) tuple = ListLayoutMetrics.Columns(list.ClientSize.Width, scrollGutter);
			if (list.Columns[0].Width != tuple.Item1)
			{
				list.Columns[0].Width = tuple.Item1;
			}
			if (list.Columns[1].Width != tuple.Item2)
			{
				list.Columns[1].Width = tuple.Item2;
			}
			if (list.Columns[2].Width != tuple.Item3)
			{
				list.Columns[2].Width = tuple.Item3;
			}
			Size size = new Size(Math.Max(1, list.ClientSize.Width - EditorLayoutMetrics.Scale(8, base.DeviceDpi)), 0);
			if (help.MaximumSize != size)
			{
				help.MaximumSize = size;
			}
			if (problem.MaximumSize != size)
			{
				problem.MaximumSize = size;
			}
		}
	}

	private void RefreshButtons()
	{
		Button button = edit;
		bool flag = (remove.Enabled = Selected >= 0);
		bool enabled = flag;
		button.Enabled = enabled;
		add.Enabled = bindings.Count < 128;
	}

	private void RefreshList(int selected = -1)
	{
		list.BeginUpdate();
		try
		{
			list.Items.Clear();
			foreach (Binding binding in bindings)
			{
				ListViewItem listViewItem = new ListViewItem(new string[3]
				{
					binding.Shortcut.Label,
					binding.ActionLabel,
					binding.PositionLabel
				});
				listViewItem.ToolTipText = string.Join(" · ", new string[3]
				{
					binding.Shortcut.Label,
					binding.ActionLabel,
					binding.PositionLabel
				}.Where((string text) => !string.IsNullOrWhiteSpace(text)));
				ListViewItem value = listViewItem;
				list.Items.Add(value);
			}
			if (selected >= 0 && selected < bindings.Count)
			{
				list.Items[selected].Selected = true;
				list.Items[selected].EnsureVisible();
			}
		}
		finally
		{
			list.EndUpdate();
		}
		problem.Text = "";
		problem.Visible = false;
		RefreshButtons();
		ReflowList();
	}

	private void Add()
	{
		using ShortcutEntryDialog shortcutEntryDialog = new ShortcutEntryDialog(null);
		if (shortcutEntryDialog.ShowDialog(this) == DialogResult.OK)
		{
			bindings.Add(shortcutEntryDialog.Value);
			RefreshList(bindings.Count - 1);
		}
	}

	private void EditSelected()
	{
		int selected = Selected;
		if (selected < 0)
		{
			return;
		}
		using ShortcutEntryDialog shortcutEntryDialog = new ShortcutEntryDialog(bindings[selected]);
		if (shortcutEntryDialog.ShowDialog(this) == DialogResult.OK)
		{
			bindings[selected] = shortcutEntryDialog.Value;
			RefreshList(selected);
		}
	}

	private void RemoveSelected()
	{
		int selected = Selected;
		if (selected >= 0)
		{
			bindings.RemoveAt(selected);
			RefreshList(Math.Min(selected, bindings.Count - 1));
		}
	}

	private void Apply()
	{
		Binding[] array = bindings.ToArray();
		string text = Bindings.Validate(array) ?? save(array);
		if (text != null)
		{
			problem.Text = text;
			problem.Visible = true;
			ReflowList();
		}
		else
		{
			base.DialogResult = DialogResult.OK;
			Close();
		}
	}
}
