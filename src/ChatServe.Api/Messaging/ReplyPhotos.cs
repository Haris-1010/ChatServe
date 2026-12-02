namespace ChatServe.Api.Messaging;

/// <summary>Catalog items whose photos belong with the current customer reply.</summary>
public sealed class ReplyPhotos
{
    public IReadOnlyList<int> ItemIds { get; set; } = [];
}
