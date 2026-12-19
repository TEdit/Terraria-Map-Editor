using System;
using TEdit.Geometry;

namespace TEdit.Configuration;

public sealed record WireRoutingPreferences(bool Enabled, WireRoutingMode Mode, bool? VerticalFirst)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public WireRoutingMode ValidMode => Enum.IsDefined(Mode) ? Mode : WireRoutingMode.Elbow90;
}
