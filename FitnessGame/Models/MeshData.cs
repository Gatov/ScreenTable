using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace FitnessGame.Models;

public interface IMeshPoint
{
    double X { get; set; }
    double Y { get; set; }
}

public class MeshData
{
    [JsonPropertyName("mesh_metadata")] public JsonElement? MeshMetadata { get; set; }
    [JsonPropertyName("morph_groups")] public List<MorphGroup> MorphGroups { get; set; } = new();
    [JsonPropertyName("static_anchors")] public List<Anchor> StaticAnchors { get; set; } = new();

    // Bypasses the browser HTTP cache so a freshly calibrated file shows up on reload.
    public static async Task<MeshData?> LoadAsync(HttpClient http)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "assets/Alice.data.json");
        req.SetBrowserRequestCache(BrowserRequestCache.NoStore);
        var resp = await http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<MeshData>();
    }
}

public class MorphGroup
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("control_points")] public List<ControlPoint> ControlPoints { get; set; } = new();
}

public class ControlPoint : IMeshPoint
{
    [JsonPropertyName("side")] public string Side { get; set; } = "center";
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("base_weight")] public double BaseWeight { get; set; } = 1;
    [JsonPropertyName("influence_radius")] public double InfluenceRadius { get; set; } = 0.1;
}

public class Anchor : IMeshPoint
{
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("description")] public string Description { get; set; } = "";
}
