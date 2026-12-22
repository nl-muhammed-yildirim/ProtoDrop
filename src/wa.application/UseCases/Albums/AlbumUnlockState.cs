namespace wa.application.UseCases.Albums;

/// <summary>Outcome of an album unlock attempt (US-034-02).</summary>
public enum AlbumUnlockState
{
    /// <summary>The password matched; a token was minted.</summary>
    Unlocked,

    /// <summary>The password did not match.</summary>
    WrongPassword,

    /// <summary>Malformed or unknown link, or an album without a password.</summary>
    NotFound
}
