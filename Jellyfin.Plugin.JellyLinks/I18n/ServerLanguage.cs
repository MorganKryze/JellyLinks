namespace Jellyfin.Plugin.JellyLinks.I18n;

/// <summary>The language of the server's own messages (activity log, webhook, stored labels): the dashboard's display language.</summary>
public sealed class ServerLanguage
{
    private readonly Func<string?> _culture;

    public ServerLanguage(Func<string?> culture) => _culture = culture;

    /// <summary>"fr" or "en"; English when the server configuration cannot be read, so no message is ever lost to it.</summary>
    public string Current
    {
        get
        {
            try
            {
                return Strings.Lang(_culture());
            }
            catch (Exception)
            {
                return "en";
            }
        }
    }
}
