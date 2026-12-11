namespace RedFox.Models;

public class Tag
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
}

public class ConversationTag
{
    public int ConversationId { get; set; }
    public int TagId { get; set; }
}
