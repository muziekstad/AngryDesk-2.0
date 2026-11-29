namespace AngryDesk;

internal static class AppRole
{
#if ANGRYDESK_CLIENT
    public static bool CanHost => true;
    public static bool CanView => false;
    public const string DisplayName = "Cliënt";
#elif ANGRYDESK_MAIN
    public static bool CanHost => false;
    public static bool CanView => true;
    public const string DisplayName = "Hoofd";
#else
    public static bool CanHost => true;
    public static bool CanView => true;
    public const string DisplayName = "Preview";
#endif
}
