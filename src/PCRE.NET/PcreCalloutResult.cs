using PCRE.Internal;

namespace PCRE;

/// <summary>
/// Specifies the result of a callout.
/// </summary>
/// <remarks>
/// A value less than or equal to <see cref="PcreErrorCode.CalloutMax"/> may also be returned to abort matching with a custom error code.
/// The error is reported in a <see cref="PcreCalloutException"/>, including during substitution.
/// </remarks>
public enum PcreCalloutResult
{
    /// <summary>
    /// Treat the callout as passing, and continue matching.
    /// </summary>
    Pass = 0,

    /// <summary>
    /// Treat the callout as failing, just as if a lookahead assertion had failed at this point.
    /// </summary>
    Fail = 1,

    /// <summary>
    /// Fail the whole match.
    /// </summary>
    Abort = PcreConstants.PCRE2_ERROR_NOMATCH
}
