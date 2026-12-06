using ApplicationPackagerUI.Services;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-103: every sidebar entry explains itself. The tip of every control of the windows, pages and controls is covered by
/// <see cref="TooltipRuleTests"/> (Q-222).
/// </summary>
public sealed class TooltipCoverageTests
{
    [Fact]
    public void EverySidebarEntryHasADescriptionThatAddsToItsTitle()
    {
        foreach (var item in SidebarRegistry.CreateDefault().Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Description), $"The sidebar entry '{item.Title}' has no description.");
            Assert.NotEqual(item.Title, item.Description);
        }
    }
}
