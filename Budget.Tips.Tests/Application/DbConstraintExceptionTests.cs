using Budget.Tips.Application.Exceptions;
using Xunit;

namespace Budget.Tips.Tests.Application;

public sealed class DbConstraintExceptionTests
{
    // ── FromOracleException — constraint name parsing ────────────────────────

    [Theory]
    [InlineData(
        "ORA-02290: check constraint (DLAUAT.CK_BSREP_REQ_STATUS) violated",
        "DLAUAT.CK_BSREP_REQ_STATUS")]
    [InlineData(
        "ORA-02290: check constraint (CK_SOME_OTHER_COLUMN) violated",
        "CK_SOME_OTHER_COLUMN")]
    [InlineData(
        "ORA-02290: check constraint (SCHEMA.TABLE_COL_CHK) violated",
        "SCHEMA.TABLE_COL_CHK")]
    public void FromOracleException_ParsesConstraintNameFromMessage(
        string oracleMessage, string expectedName)
    {
        var inner = new Exception(oracleMessage);
        var ex = DbConstraintException.FromOracleException(inner);

        Assert.Equal(expectedName, ex.ConstraintName);
    }

    [Fact]
    public void FromOracleException_UnparsableMessage_FallsBackToUnknown()
    {
        var inner = new Exception("some unexpected format with no parens");
        var ex = DbConstraintException.FromOracleException(inner);

        Assert.Equal("(unknown)", ex.ConstraintName);
    }

    [Fact]
    public void FromOracleException_ParsesOracleNumber()
    {
        var inner = new Exception("ORA-02290: check constraint (X.Y) violated");
        var ex = DbConstraintException.FromOracleException(inner);

        Assert.Equal(2290, ex.OracleNumber);
    }

    [Fact]
    public void FromOracleException_PreservesOriginalMessageVerbatim()
    {
        const string raw = "ORA-02290: check constraint (DLAUAT.CK_BSREP_REQ_STATUS) violated";
        var inner = new Exception(raw);
        var ex = DbConstraintException.FromOracleException(inner);

        Assert.Equal(raw, ex.OracleMessage);
    }

    [Fact]
    public void FromOracleException_ChainedAsInnerException()
    {
        var inner = new Exception("ORA-02290: check constraint (X.Y) violated");
        var ex = DbConstraintException.FromOracleException(inner);

        Assert.Same(inner, ex.InnerException);
    }

    // ── IsInvalidOperationException — controller catch order ────────────────

    [Fact]
    public void DbConstraintException_IsInvalidOperationException()
    {
        // DbConstraintException extends InvalidOperationException so it is caught
        // by the more-specific catch block before the generic InvalidOperationException
        // catch — as long as it appears first in the catch chain.
        var ex = DbConstraintException.FromOracleException(new Exception("ORA-02290: (X)"));
        Assert.IsAssignableFrom<InvalidOperationException>(ex);
    }
}
