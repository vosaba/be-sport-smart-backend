namespace Bss.Infrastructure.Email.Abstractions;

/// <summary>
/// What kind of email a template is. It picks the layout's footer:
/// parent notifications (<see cref="CombineDay"/>, <see cref="MeasureAgain"/>) carry "Email settings" and an
/// unsubscribe link for their category (README decision 7); <see cref="Staff"/> emails go to the admin address and
/// carry no unsubscribe link; <see cref="Account"/> emails (password reset) answer the person's own request and
/// carry no unsubscribe link either.
/// </summary>
public enum EmailCategory
{
    CombineDay,
    MeasureAgain,
    Staff,
    Account,
}

public static class EmailCategories
{
    /// <summary>Parent notification emails: they need an unsubscribe link and follow the parent's email settings.</summary>
    public static bool IsParentNotification(this EmailCategory category)
        => category is EmailCategory.CombineDay or EmailCategory.MeasureAgain;
}
