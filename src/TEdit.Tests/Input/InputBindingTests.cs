using System.Windows.Input;
using TEdit.Input;
using Shouldly;
using InputBinding = TEdit.Input.InputBinding;
using InputType = TEdit.Input.InputType;

namespace TEdit.Tests.Input;

public class InputBindingTests
{
    [Test]
    public void Keyboard_CreatesValidBinding()
    {
        var binding = InputBinding.Keyboard(Key.C, ModifierKeys.Control);

        binding.Type.ShouldBe(InputType.Keyboard);
        binding.Key.ShouldBe(Key.C);
        binding.Modifiers.ShouldBe(ModifierKeys.Control);
        binding.IsValid.ShouldBeTrue();
    }

    [Test]
    public void Mouse_CreatesValidBinding()
    {
        var binding = InputBinding.Mouse(TEditMouseButton.Left, ModifierKeys.Shift);

        binding.Type.ShouldBe(InputType.Mouse);
        binding.MouseButton.ShouldBe(TEditMouseButton.Left);
        binding.Modifiers.ShouldBe(ModifierKeys.Shift);
        binding.IsValid.ShouldBeTrue();
    }

    [Test]
    public void Wheel_CreatesValidBinding()
    {
        var binding = InputBinding.Wheel(MouseWheelDirection.Up, ModifierKeys.Control);

        binding.Type.ShouldBe(InputType.MouseWheel);
        binding.MouseWheel.ShouldBe(MouseWheelDirection.Up);
        binding.Modifiers.ShouldBe(ModifierKeys.Control);
        binding.IsValid.ShouldBeTrue();
    }

    [Test]
    public void Default_IsNotValid()
    {
        var binding = default(InputBinding);

        binding.Type.ShouldBe(InputType.None);
        binding.IsValid.ShouldBeFalse();
    }

    [Test]
    [Arguments("Ctrl+C", Key.C, ModifierKeys.Control)]
    [Arguments("Shift+A", Key.A, ModifierKeys.Shift)]
    [Arguments("Alt+F4", Key.F4, ModifierKeys.Alt)]
    [Arguments("Ctrl+Shift+S", Key.S, ModifierKeys.Control | ModifierKeys.Shift)]
    [Arguments("Z", Key.Z, ModifierKeys.None)]
    public void Parse_KeyboardBindings(string input, Key expectedKey, ModifierKeys expectedModifiers)
    {
        var binding = InputBinding.Parse(input);

        binding.Type.ShouldBe(InputType.Keyboard);
        binding.Key.ShouldBe(expectedKey);
        binding.Modifiers.ShouldBe(expectedModifiers);
    }

    [Test]
    [Arguments("LeftClick", TEditMouseButton.Left, ModifierKeys.None)]
    [Arguments("RightClick", TEditMouseButton.Right, ModifierKeys.None)]
    [Arguments("MiddleClick", TEditMouseButton.Middle, ModifierKeys.None)]
    [Arguments("Ctrl+LeftClick", TEditMouseButton.Left, ModifierKeys.Control)]
    [Arguments("Shift+RightClick", TEditMouseButton.Right, ModifierKeys.Shift)]
    [Arguments("Mouse4", TEditMouseButton.XButton1, ModifierKeys.None)]
    [Arguments("Mouse5", TEditMouseButton.XButton2, ModifierKeys.None)]
    public void Parse_MouseBindings(string input, TEditMouseButton expectedButton, ModifierKeys expectedModifiers)
    {
        var binding = InputBinding.Parse(input);

        binding.Type.ShouldBe(InputType.Mouse);
        binding.MouseButton.ShouldBe(expectedButton);
        binding.Modifiers.ShouldBe(expectedModifiers);
    }

    [Test]
    [Arguments("WheelUp", MouseWheelDirection.Up, ModifierKeys.None)]
    [Arguments("WheelDown", MouseWheelDirection.Down, ModifierKeys.None)]
    [Arguments("Ctrl+WheelUp", MouseWheelDirection.Up, ModifierKeys.Control)]
    [Arguments("Shift+WheelDown", MouseWheelDirection.Down, ModifierKeys.Shift)]
    public void Parse_WheelBindings(string input, MouseWheelDirection expectedDirection, ModifierKeys expectedModifiers)
    {
        var binding = InputBinding.Parse(input);

        binding.Type.ShouldBe(InputType.MouseWheel);
        binding.MouseWheel.ShouldBe(expectedDirection);
        binding.Modifiers.ShouldBe(expectedModifiers);
    }

    [Test]
    [Arguments("")]
    [Arguments("None")]
    [Arguments(null)]
    public void Parse_InvalidReturnsDefault(string? input)
    {
        var binding = InputBinding.Parse(input!);

        binding.IsValid.ShouldBeFalse();
    }

    [Test]
    public void ToString_Keyboard_FormatsCorrectly()
    {
        var binding = InputBinding.Keyboard(Key.C, ModifierKeys.Control);
        binding.ToString().ShouldBe("Ctrl+C");
    }

    [Test]
    public void ToString_KeyboardMultipleModifiers_FormatsCorrectly()
    {
        var binding = InputBinding.Keyboard(Key.S, ModifierKeys.Control | ModifierKeys.Shift);
        binding.ToString().ShouldBe("Ctrl+Shift+S");
    }

    [Test]
    public void ToString_Mouse_FormatsCorrectly()
    {
        var binding = InputBinding.Mouse(TEditMouseButton.Left, ModifierKeys.Control);
        binding.ToString().ShouldBe("Ctrl+LeftClick");
    }

    [Test]
    public void ToString_Wheel_FormatsCorrectly()
    {
        var binding = InputBinding.Wheel(MouseWheelDirection.Up, ModifierKeys.None);
        binding.ToString().ShouldBe("WheelUp");
    }

    [Test]
    public void RoundTrip_PreservesBinding()
    {
        var original = InputBinding.Keyboard(Key.Z, ModifierKeys.Control);
        var serialized = original.ToString();
        var parsed = InputBinding.Parse(serialized);

        parsed.ShouldBe(original);
    }

    [Test]
    public void Equals_SameBindings_AreEqual()
    {
        var a = InputBinding.Keyboard(Key.A, ModifierKeys.Control);
        var b = InputBinding.Keyboard(Key.A, ModifierKeys.Control);

        b.ShouldBe(a);
        (a == b).ShouldBeTrue();
        (a != b).ShouldBeFalse();
    }

    [Test]
    public void Equals_DifferentBindings_AreNotEqual()
    {
        var a = InputBinding.Keyboard(Key.A, ModifierKeys.Control);
        var b = InputBinding.Keyboard(Key.B, ModifierKeys.Control);

        b.ShouldNotBe(a);
        (a == b).ShouldBeFalse();
        (a != b).ShouldBeTrue();
    }

    [Test]
    public void GetHashCode_SameBindings_SameHash()
    {
        var a = InputBinding.Keyboard(Key.A, ModifierKeys.Control);
        var b = InputBinding.Keyboard(Key.A, ModifierKeys.Control);

        b.GetHashCode().ShouldBe(a.GetHashCode());
    }
}
