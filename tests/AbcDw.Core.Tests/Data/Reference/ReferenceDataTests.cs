using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Data.Reference;

public sealed class ReferenceDataTests
{
    private static ReferenceData Countries(
        string id = "countries", string[]? columns = null, string[]? keyColumns = null) => new()
    {
        Id = id,
        Columns = (columns ?? ["code", "label"])
            .Select(name => new SqlColumn { Name = new(name), DataKind = SqlDataKind.String })
            .ToArray(),
        KeyColumns = (keyColumns ?? ["code"]).Select(name => new SqlColumnName(name)).ToArray(),
    };

    [Fact]
    public void NamesAreMadeFromTheId()
    {
        var countries = Countries();

        countries.Check();

        Assert.Equal(new SqlObjectName("reference", "countries"), countries.Table);
        Assert.Equal(new SqlObjectName("reference", "countries__audit"), countries.AuditTable);
        Assert.Equal(countries.Table, ReferenceData.TableOf("countries"));
        Assert.Equal(countries.AuditTable, ReferenceData.AuditTableOf("countries"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1st")]
    [InlineData("has space")]
    [InlineData("countries__audit")]
    [InlineData("a__b")]
    [InlineData("a_reference_id_that_is_one_character_long")]
    public void InvalidIdIsRejected(string id)
    {
        Assert.Throws<ArgumentException>(() => Countries(id).Check());
        Assert.Throws<ArgumentException>(() => ReferenceData.CheckId(id));
    }

    [Fact]
    public void LongestIdIsAccepted()
    {
        var id = new string('a', ReferenceData.MaxIdLength);

        Countries(id).Check();
    }

    [Fact]
    public void ReferenceNeedsColumnsAndAKeyMadeOfThem()
    {
        Assert.Throws<ArgumentException>(() => Countries(columns: [], keyColumns: []).Check());
        Assert.Throws<ArgumentException>(() => Countries(keyColumns: []).Check());
        Assert.Throws<ArgumentException>(() => Countries(keyColumns: ["missing"]).Check());
        Assert.Throws<ArgumentException>(() => Countries(keyColumns: ["code", "code"]).Check());
        Assert.Throws<ArgumentException>(() => Countries(columns: ["code", "label", "label"]).Check());
    }

    [Theory]
    [InlineData("__audit_event")]
    [InlineData("__audit_anything")]
    [InlineData("__AUDIT_event_at")]
    public void ColumnNameKeptForTheAuditTableIsRejected(string column)
    {
        Assert.Throws<ArgumentException>(() => Countries(columns: ["code", column]).Check());
    }

    [Fact]
    public void ColumnNameThatOnlyLooksLikeAnAuditNameIsAccepted()
    {
        Countries(columns: ["code", "audit_event", "_audit_event"]).Check();
    }
}
