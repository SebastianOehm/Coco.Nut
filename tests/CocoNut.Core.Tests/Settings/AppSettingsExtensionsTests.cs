using CocoNut.Core.Actions;
using CocoNut.Core.Settings;

namespace CocoNut.Core.Tests.Settings;

public class AppSettingsExtensionsTests
{
    [Fact]
    public void A_clone_has_equal_content()
    {
        var settings = new AppSettings();
        settings.Actions.Rules.Add(new ActionRule { Name = "A" });

        Assert.True(settings.ContentEquals(settings.Clone()));
    }

    [Fact]
    public void A_changed_value_makes_the_content_differ()
    {
        var settings = new AppSettings();
        var copy = settings.Clone();

        copy.Connection.Host = "elsewhere";

        Assert.False(settings.ContentEquals(copy));
    }

    [Fact]
    public void A_changed_rule_makes_the_content_differ()
    {
        var settings = new AppSettings();
        settings.Actions.Rules.Add(new ActionRule { Name = "A" });
        var copy = settings.Clone();

        copy.Actions.Rules[0].Name = "B";

        Assert.False(settings.ContentEquals(copy));
    }
}
