using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace AbcDw.Server.Tests;

/// <summary>Shared helpers for the API tests.</summary>
public abstract class ApiTests(ApiFixture api)
{
    protected ApiFixture Api { get; } = api;

    protected HttpClient Client => Api.Client;

    /// <summary>Returns a reference ID that no other test uses, so tests can share one database.</summary>
    protected static string Unique(string prefix = "ref") => $"{prefix}_{Guid.NewGuid():N}";

    /// <summary>The request that creates a reference of countries keyed on a text <c>code</c>.</summary>
    protected static object Countries(string id) => new
    {
        id,
        columns = new object[]
        {
            new { name = "code", dataKind = "String", isNullable = false },
            new { name = "label", dataKind = "String" },
            new { name = "rank", dataKind = "Int32" },
        },
        keyColumns = new[] { "code" },
    };

    protected async Task<string> CreateCountriesAsync()
    {
        var id = Unique();
        await ReadAsync(await Client.PostAsJsonAsync("/api/references", Countries(id)), HttpStatusCode.Created);
        return id;
    }

    /// <summary>Adds rows of countries, each given as code, label, and rank.</summary>
    protected async Task AddCountriesAsync(string id, params (string Code, string? Label, int? Rank)[] countries)
    {
        var rows = countries.Select(country => new { code = country.Code, label = country.Label, rank = country.Rank });
        await ReadAsync(await Client.PostAsJsonAsync($"/api/references/{id}/rows", new { rows }), HttpStatusCode.OK);
    }

    /// <summary>Checks the status of a response and reads its body as JSON.</summary>
    protected static async Task<JsonNode> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected} but got {response.StatusCode}: {body}");
        return JsonNode.Parse(body) ?? throw new InvalidOperationException("The response has no body.");
    }

    protected async Task<JsonNode> GetAsync(string path) => await ReadAsync(await Client.GetAsync(path), HttpStatusCode.OK);

    /// <summary>
    /// Checks that a response is a problem document with the expected status, whose detail
    /// holds the expected text.
    /// </summary>
    protected static async Task AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode expected, string? detailContains = null)
    {
        var problem = await ReadAsync(response, expected);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal((int)expected, problem["status"]!.GetValue<int>());
        if (detailContains is not null)
        {
            Assert.Contains(detailContains, problem["detail"]?.GetValue<string>() ?? "", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The values of one column of a row set, as text, with null for a JSON null.</summary>
    protected static string?[] Column(JsonNode rowSet, string name)
    {
        var index = rowSet["columns"]!.AsArray().Select(column => column!["name"]!.GetValue<string>()).ToList().IndexOf(name);
        Assert.True(index >= 0, $"The row set has no column named '{name}'.");
        return rowSet["rows"]!.AsArray().Select(row => row![index]?.ToString()).ToArray();
    }
}
