using Sadk.Formats.Resources;
using Xunit;

namespace Sadk.Tests.Formats;

public class TextResourceScriptsTests
{
    [Fact]
    public void APlainThemeIsData()
    {
        const string theme = """
            [gd_resource type="Theme" load_steps=3 format=3]

            [ext_resource type="FontFile" path="vfs://fonts/main.ttf" id="1_f"]
            [ext_resource type="Texture2D" path="res://icon.png" id="2_t"]

            [sub_resource type="StyleBoxFlat" id="1"]
            bg_color = Color(0, 0, 0, 1)

            [resource]
            default_font = ExtResource("1_f")
            Label/colors/description = Color(1, 1, 1, 1)
            """;
        Assert.Null(TextResourceScripts.Find(theme));
    }

    [Theory]
    // a script embedded in the file, which Godot runs as it loads the resource
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[sub_resource type=\"GDScript\" id=\"1\"]\nscript/source = \"func _init(): pass\"\n[resource]\nscript = SubResource(\"1\")")]
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[ext_resource type=\"Script\" path=\"vfs://ui/x.gd\" id=\"1\"]\n[resource]")]
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[ext_resource type=\"CSharpScript\" path=\"vfs://ui/x.cs\" id=\"1\"]\n[resource]")]
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[resource]\n  script = ExtResource(\"1\")")]
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[resource]\nmetadata/x = Object(GDScript,\"script/source\":\"func _init(): pass\")")]
    // a file outside the game's file systems, which no layer's test reaches
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[ext_resource type=\"Theme\" path=\"user://other.tres\" id=\"1\"]\n[resource]")]
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[ext_resource type=\"Theme\" path=\"/srv/other.tres\" id=\"1\"]\n[resource]")]
    [InlineData("[gd_resource type=\"Theme\" format=3]\n[ext_resource type=\"Theme\" path=\"../../other.tres\" id=\"1\"]\n[resource]")]
    public void AScriptOrAFileOutsideIsNamed(string text) => Assert.NotNull(TextResourceScripts.Find(text));
}
