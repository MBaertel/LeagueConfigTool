using LeagueCfg.Core;

namespace LeagueCfg.Tests;

public class ProfileNameTests
{
    [Theory]
    [InlineData("Ranked")]
    [InlineData("ARAM 2026")]
    [InlineData("my-profile_v1.2")]
    [InlineData("Größe")]
    public void Valid_names_pass(string name) => Assert.Null(ProfileName.GetError(name));

    [Theory]
    [InlineData("")]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("nul.txt")]
    [InlineData("COM1")]
    [InlineData("LPT9.backup")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("x:y")]
    [InlineData("name.")]
    [InlineData(" lead")]
    [InlineData("trail ")]
    [InlineData("..")]
    [InlineData("_none")]
    [InlineData("_NONE")]
    public void Invalid_names_fail(string name) => Assert.NotNull(ProfileName.GetError(name));

    [Fact]
    public void Max_length_is_64()
    {
        Assert.Null(ProfileName.GetError(new string('a', 64)));
        Assert.NotNull(ProfileName.GetError(new string('a', 65)));
    }

    [Fact]
    public void Validate_throws_invalid_arguments()
    {
        var ex = Assert.Throws<LeagueCfgException>(() => ProfileName.Validate("CON"));
        Assert.Equal(ExitCode.InvalidArguments, ex.Code);
    }
}
