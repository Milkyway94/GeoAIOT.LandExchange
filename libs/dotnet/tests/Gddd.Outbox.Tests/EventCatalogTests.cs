using Gddd.Testing;
using YamlDotNet.RepresentationModel;

namespace Gddd.Outbox.Tests;

public sealed class EventCatalogTests
{
    private static YamlMappingNode LoadCatalog()
    {
        using var reader = new StreamReader(Path.Combine(RepoPaths.Contracts, "events", "catalog.yaml"));
        var stream = new YamlStream();
        stream.Load(reader);
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static string Scalar(YamlMappingNode node, string key) => ((YamlScalarNode)node.Children[new YamlScalarNode(key)]).Value!;

    [Fact]
    public void Catalog_table_matches_contracts_events_catalog_yaml()
    {
        var root = LoadCatalog();
        Assert.Equal(EventCatalog.CatalogVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), Scalar(root, "catalog_version"));

        var events = ((YamlSequenceNode)root.Children[new YamlScalarNode("events")]).Children.Cast<YamlMappingNode>().ToArray();
        var fromYaml = events
            .Select(e => new EventDefinition(
                Scalar(e, "name"),
                int.Parse(Scalar(e, "version"), System.Globalization.CultureInfo.InvariantCulture),
                Scalar(e, "aggregate_type"),
                Scalar(e, "kafka_topic"),
                Scalar(e, "partition_key")))
            .OrderBy(e => e.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(47, fromYaml.Length);
        Assert.Equal(fromYaml, EventCatalog.All.OrderBy(e => e.Name, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Service_list_matches_contracts_events_catalog_yaml()
    {
        var root = LoadCatalog();
        var fromYaml = ((YamlSequenceNode)root.Children[new YamlScalarNode("services")]).Children
            .Select(n => ((YamlScalarNode)n).Value!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(fromYaml, EventCatalog.Services.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Every_catalog_event_has_a_schema_file()
    {
        foreach (var definition in EventCatalog.All)
        {
            var path = Path.Combine(RepoPaths.Contracts, "events", "schemas", $"{definition.Name}.v{definition.Version}.schema.json");
            Assert.True(File.Exists(path), path);
        }
    }

    [Fact]
    public void Unknown_event_name_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => EventCatalog.Get("case.teleported"));
    }
}
