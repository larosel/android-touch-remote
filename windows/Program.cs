using System;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace GalaxyTouch;

internal static class Program
{
	[STAThread]
	private static void Main(string[] args)
	{
		ApplicationConfiguration.Initialize();
		bool flag = args != null && args.Length == 1 && args[0] == "--tray";
		using WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent();
		string text = windowsIdentity.User?.Value ?? "user";
		bool createdNew;
		using Mutex mutex = new Mutex(initiallyOwned: true, "Local\\GalaxyTouch_" + text, out createdNew);
		if (!createdNew)
		{
			if (!flag)
			{
				MessageBox.Show($"이미 실행 중입니다. 알림 영역의 {AppInfo.Name} 아이콘을 더블클릭해 여세요.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
			}
			return;
		}
		try
		{
			using TouchForm touchForm = new TouchForm();
			ApplicationContext context = new ApplicationContext();
			try
			{
				touchForm.FormClosed += delegate
				{
					context.ExitThread();
				};
				if (!flag)
				{
					touchForm.Show();
				}
				else
				{
					_ = touchForm.Handle;
				}
				Application.Run(context);
			}
			finally
			{
				if (context != null)
				{
					((IDisposable)context).Dispose();
				}
			}
		}
		finally
		{
			mutex.ReleaseMutex();
		}
	}
}
