using System.Runtime.InteropServices;

namespace DesktopCompanion.Win32;

internal static class Shell32
{
    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    public static QUERY_USER_NOTIFICATION_STATE QueryUserNotificationState()
    {
        try
        {
            int hr = SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE state);
            if (hr == 0)
            {
                return state;
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return QUERY_USER_NOTIFICATION_STATE.QUNS_ACCEPTS_NOTIFICATIONS;
    }
}
