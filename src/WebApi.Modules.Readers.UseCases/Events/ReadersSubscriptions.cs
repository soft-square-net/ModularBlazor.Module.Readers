namespace soft.square.net.WebApi.Modules.Readers.UseCases.Events;

/// <summary>
/// The events the module handles (the manifest's Subscriptions). They are other modules' contracts, named here by their
/// type and read by their JSON: the module references no package of theirs.
/// </summary>
public static class ReadersSubscriptions
{
    public const string PostChanged = "content.post-changed.v1";
    public const string PostStateChanged = "content.post-state-changed.v1";
    public const string PostCategoriesChanged = "content.post-categories-changed.v1";
    public const string PostUnitChanged = "content.post-unit-changed.v1";
    // What readers get changed (a Content that has them sends them beside the events above).
    public const string PostPublished = "content.post-published.v1";
    public const string PostUpdated = "content.post-updated.v1";
    public const string PostUnpublished = "content.post-unpublished.v1";
    // ContentDesigner: the pages of a post changed (its design was published or withdrawn, with or without a page per view).
    public const string DesignPublished = "contentdesigner.design-published.v1";
    /// <summary>A public author record was published, changed or withdrawn.</summary>
    public const string AuthorChanged = "content.author-changed.v1";
    public const string UnitUpdated = "org.unit-updated.v1";

    public static IReadOnlyList<string> All { get; } =
    [
        PostChanged, PostStateChanged, PostCategoriesChanged, PostUnitChanged, PostPublished, PostUpdated, PostUnpublished,
        DesignPublished, UnitUpdated, AuthorChanged
    ];
}
