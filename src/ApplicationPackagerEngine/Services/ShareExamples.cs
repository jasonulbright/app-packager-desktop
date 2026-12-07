namespace ApplicationPackagerEngine.Services;

/// <summary>
/// The content share examples that the app shows before the user enters a share. The text of each example stands here once: the settings of the app, the setup checklist and the
/// rules that merge the data of a site read these constants, so a settings file that holds an example is never taken for a share that the user chose.
/// </summary>
public static class ShareExamples
{
    /// <summary>The example of today. It is not a content folder.</summary>
    public const string Current = @"\\fileserver\ContentShare$";

    /// <summary>The example of the earlier versions. A settings file that still holds it has no share that the user chose.</summary>
    public const string Earlier = @"\\fileserver\sccm$";
}
