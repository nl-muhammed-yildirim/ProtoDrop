using wa.domain.Errors;

namespace wa.domain.unit.Documents;

/// <summary>US-031-01 (EC-031-3, EC-031-5): SIGNATURE_TOO_LARGE and SIGN_STATE_CHANGED are closed-list codes with pinned status and title.</summary>
public class SignProblemCodesTests
{
    [Fact]
    public void SignatureTooLarge_PinsWireStringStatusAndTitle()
    {
        Assert.Equal("SIGNATURE_TOO_LARGE", ProblemCodes.SignatureTooLarge);
        Assert.Equal(422, ProblemCodes.StatusOf(ProblemCodes.SignatureTooLarge));
        Assert.Equal("Signature too large", ProblemCodes.TitleOf(ProblemCodes.SignatureTooLarge));
    }

    [Fact]
    public void SignStateChanged_PinsWireStringStatusAndTitle()
    {
        Assert.Equal("SIGN_STATE_CHANGED", ProblemCodes.SignStateChanged);
        Assert.Equal(409, ProblemCodes.StatusOf(ProblemCodes.SignStateChanged));
        Assert.Equal("Sign state changed", ProblemCodes.TitleOf(ProblemCodes.SignStateChanged));
    }

    [Fact]
    public void MaxImageBytes_IsOneMegabyte() => Assert.Equal(1_048_576, Signature.MaxImageBytes);
}
