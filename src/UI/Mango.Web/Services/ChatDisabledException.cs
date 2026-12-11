namespace Mango.Web.Services;

/// <summary>Thrown when ChatAgent refuses a prompt because chat is turned off.</summary>
public class ChatDisabledException : Exception
{
    public ChatDisabledException() : base("Chat is turned off.")
    {
    }
}
