using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

internal static class WindowsGestureSettings
{
    private const string TouchpadUri = "ms-settings:devices-touchpad";

    internal static void Open()
    {
        try
        {
            Process.Start(new ProcessStartInfo(TouchpadUri) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            return;
        }

        var navigation = new Thread(OpenAdvancedGestures);
        navigation.SetApartmentState(ApartmentState.MTA);
        navigation.Start();
        navigation.Join();
    }

    private static void OpenAdvancedGestures()
    {
        var link = new PropertyCondition(AutomationElement.AutomationIdProperty,
            "SystemSettings_Input_Touch_AdvancedGesturesLink_ButtonEntityItem");
        var timeout = Stopwatch.StartNew();
        while (timeout.Elapsed < TimeSpan.FromSeconds(4))
        {
            foreach (var settings in Process.GetProcessesByName("SystemSettings"))
            {
                using (settings)
                {
                    if (TryInvokeLink(settings.Id, link))
                        return;
                }
            }
            Thread.Sleep(150);
        }
    }

    private static bool TryInvokeLink(int processId, Condition link)
    {
        try
        {
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children, new OrCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
                new PropertyCondition(AutomationElement.ClassNameProperty, "ApplicationFrameWindow")));
            foreach (AutomationElement window in windows)
            {
                // Windows may host Settings in a frame owned by ApplicationFrameHost.
                var row = window.FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ProcessIdProperty, processId), link));
                var button = row == null ? null : row.FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "EntityItemButton"),
                    new PropertyCondition(AutomationElement.IsInvokePatternAvailableProperty, true)));
                object pattern;
                if (button != null && button.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)
                    && button.Current.IsEnabled)
                {
                    ((InvokePattern)pattern).Invoke();
                    return true;
                }
            }
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        catch (COMException) { }
        return false;
    }
}
