namespace RedFox.Models;

public class Conversation
{
    public int Id { get; set; }

    public DateTime StartedAt { get; set; }

    public DateTime EndedAt { get; set; }
    public bool IsIgnored { get; set; }
}
