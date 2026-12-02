using LogAnalyzerForWindows.Models.Reader;

namespace LogAnalyzerForWindows.Tests.Models;

public sealed class EventRecordMapperTests
{
    private const string Ns = "http://schemas.microsoft.com/win/2004/08/events/event";

    [Fact]
    public void ParseEventData_NamedData_ReturnsFieldsByName()
    {
        // Arrange
        var xml = $"""
            <Event xmlns="{Ns}"><System><EventID>4625</EventID></System>
              <EventData><Data Name="TargetUserName">bob</Data><Data Name="IpAddress">10.0.0.5</Data></EventData>
            </Event>
            """;

        // Act
        var fields = EventRecordMapper.ParseEventData(xml);

        // Assert
        Assert.Equal("bob", fields["TargetUserName"]);
        Assert.Equal("10.0.0.5", fields["IpAddress"]);
    }

    [Fact]
    public void ParseEventData_UnnamedData_NumbersThemFromParam1()
    {
        // Arrange
        var xml = $"""<Event xmlns="{Ns}"><EventData><Data>first</Data><Data>second</Data></EventData></Event>""";

        // Act
        var fields = EventRecordMapper.ParseEventData(xml);

        // Assert
        Assert.Equal(["Param1", "Param2"], fields.Keys);
        Assert.Equal("second", fields["Param2"]);
    }

    [Fact]
    public void ParseEventData_UserData_ReturnsTheProviderElementChildren()
    {
        // Arrange
        var xml = $"""
            <Event xmlns="{Ns}"><UserData>
              <LogFileCleared xmlns="http://manifests.microsoft.com/win/2004/08/windows/eventlog">
                <SubjectUserName>admin</SubjectUserName><Channel>Security</Channel>
              </LogFileCleared>
            </UserData></Event>
            """;

        // Act
        var fields = EventRecordMapper.ParseEventData(xml);

        // Assert
        Assert.Equal("admin", fields["SubjectUserName"]);
        Assert.Equal("Security", fields["Channel"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<Event><EventData>")]
    public void ParseEventData_MissingOrMalformedXml_ReturnsNoFields(string? xml)
    {
        // Act
        var fields = EventRecordMapper.ParseEventData(xml);

        // Assert
        Assert.Empty(fields);
    }

    [Fact]
    public void ToJson_CyrillicValue_IsStoredReadableAndRoundTrips()
    {
        // Arrange
        var fields = new Dictionary<string, string> { ["ServiceName"] = "Служба печати" };

        // Act
        var json = EventRecordMapper.ToJson(fields);
        var parsed = EventRecordMapper.FromJson(json);

        // Assert
        Assert.Contains("Служба печати", json, StringComparison.Ordinal); // not \u escapes: full-text search needs the words
        Assert.Equal("Служба печати", parsed["ServiceName"]);
    }

    [Fact]
    public void FormatXml_OneLineXml_IndentsIt()
    {
        // Arrange
        var xml = $"""<Event xmlns="{Ns}"><System><EventID>7</EventID></System></Event>""";

        // Act
        var formatted = EventRecordMapper.FormatXml(xml);

        // Assert
        Assert.Contains($"{Environment.NewLine}  <System>", formatted, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatXml_MalformedXml_ReturnsItUnchanged()
    {
        // Act and Assert
        Assert.Equal("<Event><System>", EventRecordMapper.FormatXml("<Event><System>"));
    }

    [Fact]
    public void ToJson_NoFields_ReturnsNull()
    {
        // Act and Assert
        Assert.Null(EventRecordMapper.ToJson(new Dictionary<string, string>()));
    }

    [Fact]
    public void BuildFallbackMessage_Fields_ListsTheNonEmptyOnes()
    {
        // Arrange
        var fields = new Dictionary<string, string> { ["A"] = "1", ["B"] = " ", ["C"] = "three " };

        // Act
        var message = EventRecordMapper.BuildFallbackMessage(fields);

        // Assert
        Assert.Equal("A: 1; C: three", message);
    }
}
