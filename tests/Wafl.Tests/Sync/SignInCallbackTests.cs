using Wafl.Sync;

namespace Wafl.Tests.Sync;

public class SignInCallbackTests
{
    [Fact]
    public void Parse_CodeWithTheRightState_IsTheCode() =>
        SignInCallback.Parse("c0de", null, "state", "state").Should().Be(new SignInCallback("c0de", null));

    [Theory]
    [InlineData(null)]
    [InlineData("other")]
    public void Parse_WrongOrMissingState_IsIgnored(string? state) =>
        SignInCallback.Parse("c0de", null, state, "state").Should().BeNull();

    [Theory]
    [InlineData("full", "Full")]
    [InlineData("github", "GitHub")]
    [InlineData("denied", "Denied")]
    [InlineData("something new", "Denied")]
    public void Parse_Error_SaysWhich(string error, string expected) =>
        SignInCallback.Parse(null, error, "state", "state")!.Error.ToString().Should().Be(expected);

    [Fact]
    public void Parse_NoCodeAndNoError_IsDenied() =>
        SignInCallback.Parse(null, null, "state", "state")!.Error.Should().Be(SignInError.Denied);

    [Fact]
    public void NewState_IsWhatTheServerAccepts()
    {
        string state = SignInCallback.NewState();

        state.Should().MatchRegex("^[A-Za-z0-9_-]{16,128}$");
        SignInCallback.NewState().Should().NotBe(state);
    }

    [Fact]
    public void StartAddress_CarriesThePortAndState() =>
        SignInCallback.StartAddress("https://sync.example", 51234, "abc_DEF-1").AbsoluteUri
            .Should().Be("https://sync.example/signin?port=51234&state=abc_DEF-1");
}
