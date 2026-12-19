using System.Reflection;

namespace CtxDrop.Tests;

[Collection("Native menu focus")]
public class ParamResetTests
{
    [Fact]
    public async Task Reset_button_restores_defaults_and_forgets_only_this_actions_last_options()
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new Settings();
                var persisted = new Settings();
                foreach (var s in new[] { settings, persisted })
                {
                    s.LastParams["test.options"] = new() { ["level"] = "70" };
                    s.LastParams["test.other"] = new() { ["value"] = "kept" };
                    s.ParameterPresets["test.options"] = [new ParameterPreset { Name = "My preset", Values = new() { ["level"] = "80" } }];
                }
                var action = new DropAction
                {
                    Id = "test.options", Title = "Reset test", Section = Sections.Text,
                    Params = [new("level", "Level", ParamKind.Int, "40", Min: 1, Max: 100),
                              new("secret", "Secret", ParamKind.Text, "", Sensitive: true)]
                };
                var type = typeof(Settings).Assembly.GetType("CtxDrop.UI.ParamDialog", true)!;
                Action<Action<Settings>> persist = update => update(persisted);
                using var dialog = (Form)Activator.CreateInstance(type,
                    [action, settings.LastParams[action.Id], 1, settings, persist])!;
                dialog.Opacity = 0;
                dialog.Location = new(-32000, -32000);
                dialog.Show();
                var fields = (Dictionary<string, Control>)type.GetField("_inputs", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;
                var level = Assert.IsType<NumericUpDown>(fields["level"]);
                var secret = Assert.IsType<TextBox>(fields["secret"]);
                Assert.Equal(70, level.Value);
                secret.Text = "synthetic";
                var reset = Assert.IsType<Button>(Assert.Single(dialog.Controls.Find("ResetActionOptions", true)));
                Assert.True(reset.Visible && reset.Enabled && reset.TabStop);
                reset.PerformClick();
                Assert.Equal(40, level.Value);
                Assert.Empty(secret.Text);
                Assert.Equal(DialogResult.None, dialog.DialogResult);
                foreach (var s in new[] { settings, persisted })
                {
                    Assert.DoesNotContain(action.Id, s.LastParams.Keys);
                    Assert.Equal("kept", s.LastParams["test.other"]["value"]);
                    Assert.Equal("80", Assert.Single(s.ParameterPresets[action.Id]).Values["level"]);
                }
                completed.TrySetResult();
            }
            catch (Exception ex) { completed.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(thread.Join(1000));
    }
}
