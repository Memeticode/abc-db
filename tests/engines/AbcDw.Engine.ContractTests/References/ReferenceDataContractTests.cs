using Xunit;

namespace AbcDw.Engine.ContractTests;

/// <summary>
/// A reference is a table, its audit table, and the triggers between them, managed as one by
/// <see cref="ReferenceDataController"/>. Its rows are changed with the ordinary row commands.
/// </summary>
public abstract class ReferenceDataContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    private static readonly string[] AuditColumns =
        ["__audit_event_id", "__audit_event", "__audit_event_at", "__audit_event_by", "__audit_event_comment"];

    private static readonly SqlColumnName[] CodeAndLabel = [new("code"), new("label")];

    private ReferenceDataController References => new(Controller);

    /// <summary>A reference of countries keyed on a text <c>code</c>.</summary>
    private static ReferenceData Countries() => new()
    {
        Id = Unique("ref"),
        Columns =
        [
            new SqlColumn { Name = new("code"), DataKind = SqlDataKind.String, IsNullable = false },
            new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("rank"), DataKind = SqlDataKind.Int32 },
            new SqlColumn { Name = new("details"), DataKind = SqlDataKind.JSON },
            new SqlColumn { Name = new("valid_from"), DataKind = SqlDataKind.Date },
        ],
        KeyColumns = [new("code")],
    };

    private async Task<ReferenceData> CreateCountriesAsync()
    {
        var countries = Countries();
        await References.CreateAsync(countries);
        return countries;
    }

    private Task InsertAsync(ReferenceData reference, params object?[][] rows) =>
        Controller.ExecuteAsync(new InsertRowsCommand(reference.Table, CodeAndLabel, rows));

    private Task SetLabelAsync(ReferenceData reference, string code, string label) =>
        Controller.ExecuteAsync(new UpdateRowsCommand(reference.Table, [new SqlColumnValue(new("label"), label)])
        {
            Filters = [new SqlFilter(new("code"), SqlFilterOperator.Equal, code)],
        });

    private Task DeleteAsync(ReferenceData reference, string code) =>
        Controller.ExecuteAsync(new DeleteRowsCommand(reference.Table)
        {
            Filters = [new SqlFilter(new("code"), SqlFilterOperator.Equal, code)],
        });

    /// <summary>The changes recorded for one row, oldest first, as the kind of change and the label.</summary>
    private async Task<(string Event, string? Label)[]> HistoryAsync(ReferenceData reference, string code)
    {
        var history = await References.GetRowHistoryAsync(reference.Id, [new SqlColumnValue(new("code"), code)]);
        var names = ColumnNames(history.Columns).ToList();
        return history.Rows
            .Select(row => ((string)row[names.IndexOf("__audit_event")]!, (string?)row[names.IndexOf("label")]))
            .ToArray();
    }

    // Creating, reading, dropping

    [Fact]
    public async Task CreatedReferenceHasItsTableAndAnAuditTableWithTheSameColumns()
    {
        var countries = await CreateCountriesAsync();

        var table = await Controller.QueryAsync(new GetTableQuery(countries.Table));
        Assert.NotNull(table);
        Assert.Equal(new[] { "code", "label", "rank", "details", "valid_from" }, ColumnNames(table.Columns));
        Assert.Equal(countries.KeyColumns, table.KeyColumns);

        var audit = await Controller.QueryAsync(new GetTableQuery(countries.AuditTable));
        Assert.NotNull(audit);
        Assert.Equal(
            (string[])[.. AuditColumns, "code", "label", "rank", "details", "valid_from"],
            ColumnNames(audit.Columns));
        Assert.Equal(
            new[]
            {
                SqlDataKind.Int64, SqlDataKind.String, SqlDataKind.DateTimeOffset, SqlDataKind.String, SqlDataKind.String,
                SqlDataKind.String, SqlDataKind.String, SqlDataKind.Int32, SqlDataKind.JSON, SqlDataKind.Date,
            },
            DataKinds(audit.Columns));
        Assert.Equal(new[] { new SqlColumnName("__audit_event_id") }, audit.KeyColumns);
        Assert.True(audit.Columns[0].IsGenerated);
        Assert.Empty((await Controller.QueryAsync(new GetRowsQuery(countries.AuditTable, 10))).Rows);
    }

    [Fact]
    public async Task ReferenceReadsBackAndIsListedWithoutItsAuditTable()
    {
        var countries = await CreateCountriesAsync();

        var actual = await References.GetAsync(countries.Id);
        Assert.NotNull(actual);
        Assert.Equal(countries.Id, actual.Id);
        Assert.Equal(ColumnNames(countries.Columns), ColumnNames(actual.Columns));
        Assert.Equal(DataKinds(countries.Columns), DataKinds(actual.Columns));
        Assert.Equal(countries.KeyColumns, actual.KeyColumns);

        var listed = await References.ListAsync();
        Assert.Contains(countries.Id, listed);
        Assert.DoesNotContain(countries.AuditTable.Name, listed);
        Assert.Equal(listed.Order(StringComparer.Ordinal), listed);

        Assert.Null(await References.GetAsync(Unique("ref")));
    }

    [Fact]
    public async Task CreatingAReferenceThatExistsFailsAndChangesNothing()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norway"]);

        await Assert.ThrowsAsync<SqlBatchException>(() => References.CreateAsync(countries));

        Assert.Equal(new[] { ("created", (string?)"Norway") }, await HistoryAsync(countries, "NO"));
    }

    [Fact]
    public async Task InvalidReferenceIsRejectedBeforeAnythingIsCreated()
    {
        var countries = Countries();
        var invalid = new ReferenceData { Id = countries.Id, Columns = countries.Columns, KeyColumns = [] };

        await Assert.ThrowsAsync<ArgumentException>(() => References.CreateAsync(invalid));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(countries.Table, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task PlanCanBePreviewedWithoutCreatingAnything()
    {
        var countries = Countries();

        var preview = await Controller.QueryAsync(new PreviewBatchQuery(References.PlanCreate(countries).Commands));

        Assert.True(preview.WouldSucceed, preview.Failure?.Reason);
        Assert.All(preview.Steps.Skip(1), step => Assert.NotEmpty(step.Statements));
        Assert.Null(await References.GetAsync(countries.Id));
    }

    [Fact]
    public async Task DroppedReferenceIsGoneWithItsAuditTableAndDroppingAgainDoesNothing()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norway"]);

        await References.DropAsync(countries.Id);
        await References.DropAsync(countries.Id);

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(countries.Table, SqlObjectKind.Table)));
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(countries.AuditTable, SqlObjectKind.Table)));
        Assert.DoesNotContain(countries.Id, await References.ListAsync());

        // Nothing is left behind that would stop the same reference from being created again.
        await References.CreateAsync(countries);
        await InsertAsync(countries, ["NO", "Norway"]);
        Assert.Equal(new[] { ("created", (string?)"Norway") }, await HistoryAsync(countries, "NO"));
    }

    [Fact]
    public async Task ReferenceThatAForeignKeyRefersToCannotBeDropped()
    {
        var countries = await CreateCountriesAsync();
        var orders = new SqlObjectName("warehouse", Unique("orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = orders,
            Columns = [new SqlColumn { Name = new("country"), DataKind = SqlDataKind.String }],
            ForeignKeys =
            [
                new SqlForeignKey
                {
                    Name = Unique("fk"),
                    Columns = [new("country")],
                    ReferencedTable = countries.Table,
                    ReferencedColumns = [new("code")],
                },
            ],
        }));

        await Assert.ThrowsAsync<SqlBatchException>(() => References.DropAsync(countries.Id));

        Assert.NotNull(await References.GetAsync(countries.Id));
        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(countries.AuditTable, SqlObjectKind.Table)));
    }

    // Recording changes

    [Fact]
    public async Task EveryKindOfChangeToARowIsRecordedInOrder()
    {
        var countries = await CreateCountriesAsync();
        var before = DateTimeOffset.UtcNow.AddMinutes(-5);

        await InsertAsync(countries, ["NO", "Norge"]);
        await SetLabelAsync(countries, "NO", "Norway");
        await DeleteAsync(countries, "NO");
        await InsertAsync(countries, ["NO", "Norway again"]);

        Assert.Equal(
            new[]
            {
                ("created", (string?)"Norge"),
                ("updated", "Norway"),
                ("deleted", "Norway"),
                ("undeleted", "Norway again"),
            },
            await HistoryAsync(countries, "NO"));

        // The time is filled in, and who and why are left empty for now.
        var history = await References.GetRowHistoryAsync(countries.Id, [new SqlColumnValue(new("code"), "NO")]);
        Assert.Equal(4, history.TotalRowCount);
        var ids = history.Rows.Select(row => (long)row[0]!).ToArray();
        Assert.Equal(ids.Distinct().Order(), ids);
        var times = history.Rows.Select(row => (DateTimeOffset)row[2]!).ToArray();
        Assert.All(times, time => Assert.InRange(time, before, DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.Equal(times.Order(), times);
        Assert.All(history.Rows, row => Assert.Null(row[3]));
        Assert.All(history.Rows, row => Assert.Null(row[4]));
    }

    [Fact]
    public async Task EveryColumnOfTheChangedRowIsCopied()
    {
        var countries = await CreateCountriesAsync();
        await Controller.ExecuteAsync(new InsertRowsCommand(
            countries.Table,
            [new("code"), new("label"), new("rank"), new("details"), new("valid_from")],
            [["NO", "Norway", 7, """{"capital":"Oslo"}""", new DateOnly(1905, 6, 7)]]));

        var history = await References.GetRowHistoryAsync(countries.Id, [new SqlColumnValue(new("code"), "NO")]);

        var row = Assert.Single(history.Rows);
        Assert.Equal("created", row[1]);
        Assert.Equal("NO", row[5]);
        Assert.Equal("Norway", row[6]);
        Assert.Equal(7, row[7]);
        Assert.Contains("Oslo", (string)row[8]!);
        Assert.Equal(new DateOnly(1905, 6, 7), row[9]);
    }

    [Fact]
    public async Task StatementThatChangesSeveralRowsRecordsEachOfThem()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norway"], ["SE", "Sweden"], ["DK", "Denmark"]);

        await Controller.ExecuteAsync(
            new UpdateRowsCommand(countries.Table, [new SqlColumnValue(new("rank"), 1)]) { AllRows = true });
        await Controller.ExecuteAsync(new DeleteRowsCommand(countries.Table) { AllRows = true });

        foreach (var (code, label) in new[] { ("NO", "Norway"), ("SE", "Sweden"), ("DK", "Denmark") })
        {
            Assert.Equal(
                new[] { ("created", (string?)label), ("updated", label), ("deleted", label) },
                await HistoryAsync(countries, code));
        }
    }

    [Fact]
    public async Task UpsertRecordsNewRowsAsCreatedAndExistingRowsAsUpdated()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norge"]);
        await InsertAsync(countries, ["FI", "Finland"]);
        await DeleteAsync(countries, "FI");

        await Controller.ExecuteAsync(new UpsertRowsCommand(
            countries.Table, CodeAndLabel, [["NO", "Norway"], ["SE", "Sweden"], ["FI", "Suomi"]]));

        Assert.Equal(new[] { ("created", (string?)"Norge"), ("updated", "Norway") }, await HistoryAsync(countries, "NO"));
        Assert.Equal(new[] { ("created", (string?)"Sweden") }, await HistoryAsync(countries, "SE"));
        Assert.Equal(
            new[] { ("created", (string?)"Finland"), ("deleted", "Finland"), ("undeleted", "Suomi") },
            await HistoryAsync(countries, "FI"));
    }

    [Fact]
    public async Task ChangingAKeyRecordsTheOldKeyAsDeletedAndTheNewOneAsCreated()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["UK", "United Kingdom"]);

        await Controller.ExecuteAsync(new UpdateRowsCommand(countries.Table, [new SqlColumnValue(new("code"), "GB")])
        {
            Filters = [new SqlFilter(new("code"), SqlFilterOperator.Equal, "UK")],
        });

        Assert.Equal(
            new[] { ("created", (string?)"United Kingdom"), ("deleted", "United Kingdom") },
            await HistoryAsync(countries, "UK"));
        Assert.Equal(new[] { ("created", (string?)"United Kingdom") }, await HistoryAsync(countries, "GB"));
    }

    [Fact]
    public async Task ChangeThatIsUndoneLeavesNoRecord()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norway"]);

        // The second insert repeats a key, so the whole batch is undone.
        await Assert.ThrowsAsync<SqlBatchException>(() => Controller.ExecuteAsync(new BatchCommand(
        [
            new InsertRowsCommand(countries.Table, CodeAndLabel, [["SE", "Sweden"]]),
            new InsertRowsCommand(countries.Table, CodeAndLabel, [["NO", "Again"]]),
        ])));

        Assert.Empty(await HistoryAsync(countries, "SE"));
        Assert.Equal(new[] { ("created", (string?)"Norway") }, await HistoryAsync(countries, "NO"));
    }

    [Fact]
    public async Task HistoryNeedsAValueForEachKeyColumnAndAnExistingReference()
    {
        var countries = await CreateCountriesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => References.GetRowHistoryAsync(countries.Id, []));
        await Assert.ThrowsAsync<ArgumentException>(
            () => References.GetRowHistoryAsync(countries.Id, [new SqlColumnValue(new("label"), "Norway")]));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => References.GetRowHistoryAsync(Unique("ref"), [new SqlColumnValue(new("code"), "NO")]));
    }

    [Fact]
    public async Task ChangeRecordsWhoMadeItAndWhyFromTheContextOfItsCommand()
    {
        var countries = await CreateCountriesAsync();
        var ada = new SqlContext { User = "ada@example.com", Comment = "Initial load" };
        var grace = new SqlContext { User = "grace@example.com" };

        await Controller.ExecuteAsync(new InsertRowsCommand(countries.Table, CodeAndLabel, [["NO", "Norge"]]), ada);
        await Controller.ExecuteAsync(
            new UpsertRowsCommand(countries.Table, CodeAndLabel, [["NO", "Norway"]]), grace);
        await SetLabelAsync(countries, "NO", "Kingdom of Norway");
        await Controller.ExecuteAsync(
            new DeleteRowsCommand(countries.Table) { AllRows = true },
            new SqlContext { Comment = "No longer needed" });

        var history = await References.GetRowHistoryAsync(countries.Id, [new SqlColumnValue(new("code"), "NO")]);
        Assert.Equal(
            new object?[][]
            {
                new object?[] { "created", "ada@example.com", "Initial load" },
                new object?[] { "updated", "grace@example.com", null },
                // A command with no context says nothing, also right after one that had a context.
                new object?[] { "updated", null, null },
                new object?[] { "deleted", null, "No longer needed" },
            },
            history.Rows.Select(row => new[] { row[1], row[3], row[4] }).ToArray());
    }

    [Fact]
    public async Task BatchRecordsItsOneContextForEveryChangeInIt()
    {
        var countries = await CreateCountriesAsync();
        var ada = new SqlContext { User = "ada", Comment = "Quarterly review" };

        await Controller.ExecuteAsync(
            new BatchCommand(
            [
                new InsertRowsCommand(countries.Table, CodeAndLabel, [["NO", "Norge"], ["SE", "Sweden"]]),
                new UpdateRowsCommand(countries.Table, [new SqlColumnValue(new("label"), "Norway")])
                {
                    Filters = [new SqlFilter(new("code"), SqlFilterOperator.Equal, "NO")],
                },
            ]),
            ada);
        await using (var batch = await Controller.BeginBatchAsync(new SqlContext { User = "grace" }))
        {
            await batch.ExecuteAsync(new DeleteRowsCommand(countries.Table)
            {
                Filters = [new SqlFilter(new("code"), SqlFilterOperator.Equal, "SE")],
            });
            await batch.CommitAsync();
        }

        var audit = await Controller.QueryAsync(new GetRowsQuery(countries.AuditTable, 10)
        {
            Columns = [new("__audit_event"), new("code"), new("__audit_event_by"), new("__audit_event_comment")],
        });
        Assert.Equal(
            new object?[][]
            {
                new object?[] { "created", "NO", "ada", "Quarterly review" },
                new object?[] { "updated", "NO", "ada", "Quarterly review" },
                new object?[] { "created", "SE", "ada", "Quarterly review" },
                new object?[] { "deleted", "SE", "grace", null },
            },
            // Rows added by one statement are numbered in no particular order, so the changes
            // are compared row by row.
            audit.Rows.Select(row => row.ToArray()).OrderBy(row => (string)row[1]!, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task ChangesCanBeReadNewestFirstForOneRowAndForTheWholeReference()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norge"]);
        await InsertAsync(countries, ["SE", "Sweden"]);
        await SetLabelAsync(countries, "NO", "Norway");
        await DeleteAsync(countries, "SE");
        SqlColumnValue[] norway = [new SqlColumnValue(new("code"), "NO")];

        var history = await References.GetRowHistoryAsync(countries.Id, norway, newestFirst: true);
        var latest = await References.GetRowHistoryAsync(countries.Id, norway, limit: 1, newestFirst: true);
        var all = await References.GetChangesAsync(countries.Id);
        var allNewestFirst = await References.GetChangesAsync(countries.Id, limit: 3, newestFirst: true);

        Assert.Equal(new object?[] { "updated", "created" }, history.Rows.Select(row => row[1]).ToArray());
        Assert.Equal("updated", Assert.Single(latest.Rows)[1]);
        Assert.Equal(2, latest.TotalRowCount);
        Assert.Equal(
            new object?[] { "created", "created", "updated", "deleted" }, all.Rows.Select(row => row[1]).ToArray());
        Assert.Equal(
            new object?[] { "deleted", "updated", "created" }, allNewestFirst.Rows.Select(row => row[1]).ToArray());
        Assert.Equal(4, allNewestFirst.TotalRowCount);
        await Assert.ThrowsAsync<InvalidOperationException>(() => References.GetChangesAsync(Unique("ref")));
    }

    // Changing columns

    [Fact]
    public async Task AddedColumnIsAddedToTheAuditTableAndRecordedFromThenOn()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norway"]);

        await References.AlterAsync(
            countries.Id, [new SqlColumn { Name = new("continent"), DataKind = SqlDataKind.String }], []);
        await Controller.ExecuteAsync(new UpdateRowsCommand(countries.Table, [new SqlColumnValue(new("continent"), "Europe")])
        {
            AllRows = true,
        });

        var audit = await Controller.QueryAsync(new GetTableQuery(countries.AuditTable));
        Assert.Equal("continent", audit!.Columns[^1].Name.Name);
        var history = await References.GetRowHistoryAsync(countries.Id, [new SqlColumnValue(new("code"), "NO")]);
        Assert.Equal(new object?[] { null, "Europe" }, history.Rows.Select(row => row[^1]).ToArray());
        Assert.Equal(new object?[] { "created", "updated" }, history.Rows.Select(row => row[1]).ToArray());
    }

    [Fact]
    public async Task DroppedColumnIsDroppedFromTheAuditTableAndChangesAreStillRecorded()
    {
        var countries = await CreateCountriesAsync();
        await InsertAsync(countries, ["NO", "Norge"]);

        await References.AlterAsync(countries.Id, [], [new("rank"), new("details")]);
        await SetLabelAsync(countries, "NO", "Norway");

        var table = await Controller.QueryAsync(new GetTableQuery(countries.Table));
        Assert.Equal(new[] { "code", "label", "valid_from" }, ColumnNames(table!.Columns));
        var audit = await Controller.QueryAsync(new GetTableQuery(countries.AuditTable));
        Assert.Equal((string[])[.. AuditColumns, "code", "label", "valid_from"], ColumnNames(audit!.Columns));
        Assert.Equal(new[] { ("created", (string?)"Norge"), ("updated", "Norway") }, await HistoryAsync(countries, "NO"));
    }

    [Fact]
    public async Task ColumnChangeThatCannotBeMadeChangesNeitherTable()
    {
        var countries = await CreateCountriesAsync();

        // A key column cannot be dropped, a column cannot be added twice, and the audit
        // table's own names are kept for it.
        await Assert.ThrowsAsync<ArgumentException>(() => References.AlterAsync(countries.Id, [], [new("code")]));
        await Assert.ThrowsAsync<ArgumentException>(() => References.AlterAsync(
            countries.Id, [new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String }], []));
        await Assert.ThrowsAsync<ArgumentException>(() => References.AlterAsync(
            countries.Id, [new SqlColumn { Name = new("__audit_note"), DataKind = SqlDataKind.String }], []));
        await Assert.ThrowsAsync<InvalidOperationException>(() => References.AlterAsync(Unique("ref"), [], []));

        var table = await Controller.QueryAsync(new GetTableQuery(countries.Table));
        Assert.Equal(new[] { "code", "label", "rank", "details", "valid_from" }, ColumnNames(table!.Columns));
        var audit = await Controller.QueryAsync(new GetTableQuery(countries.AuditTable));
        Assert.Equal(
            (string[])[.. AuditColumns, "code", "label", "rank", "details", "valid_from"],
            ColumnNames(audit!.Columns));

        await InsertAsync(countries, ["NO", "Norway"]);
        Assert.Equal(new[] { ("created", (string?)"Norway") }, await HistoryAsync(countries, "NO"));
    }

    [Fact]
    public async Task ReferenceWithATwoColumnKeyKeepsEachRowsHistoryApart()
    {
        var prices = new ReferenceData
        {
            Id = Unique("ref"),
            Columns =
            [
                new SqlColumn { Name = new("product"), DataKind = SqlDataKind.Int64, IsNullable = false },
                new SqlColumn { Name = new("region"), DataKind = SqlDataKind.String, IsNullable = false },
                new SqlColumn { Name = new("price"), DataKind = SqlDataKind.Decimal },
            ],
            KeyColumns = [new("product"), new("region")],
        };
        await References.CreateAsync(prices);
        SqlColumnName[] columns = [new("product"), new("region"), new("price")];
        await Controller.ExecuteAsync(new InsertRowsCommand(prices.Table, columns, [[1L, "north", 10m], [1L, "south", 12m]]));
        await Controller.ExecuteAsync(new UpsertRowsCommand(prices.Table, columns, [[1L, "south", 13m]]));

        var south = await References.GetRowHistoryAsync(
            prices.Id, [new SqlColumnValue(new("region"), "south"), new SqlColumnValue(new("product"), 1L)]);
        var north = await References.GetRowHistoryAsync(
            prices.Id, [new SqlColumnValue(new("product"), 1L), new SqlColumnValue(new("region"), "north")]);

        Assert.Equal(new object?[] { "created", "updated" }, south.Rows.Select(row => row[1]).ToArray());
        Assert.Equal(new object?[] { 12m, 13m }, south.Rows.Select(row => row[^1]).ToArray());
        Assert.Equal(new object?[] { "created" }, north.Rows.Select(row => row[1]).ToArray());
    }
}
