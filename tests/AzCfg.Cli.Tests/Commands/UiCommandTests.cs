using AzCfg.Cli.Commands;
using AzCfg.Cli.Shortcuts;
using AzCfg.Ui.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;

namespace AzCfg.Cli.Tests.Commands;

public sealed class UiCommandTests
{
    private sealed class RecordingUiCommand : UiCommand
    {
        public static UiHostOptions? Started;

        protected override Task RunHostAsync(UiHostOptions options, CancellationToken cancellationToken)
        {
            Started = options;
            return Task.CompletedTask;
        }
    }

    private static int RunRecording(params string[] args)
    {
        RecordingUiCommand.Started = null;
        var app = new CommandApp(new TypeRegistrar(new ServiceCollection()));
        app.Configure(c => c.AddCommand<RecordingUiCommand>("ui"));
        return app.Run(args);
    }

    [Fact]
    public void Defaults_are_a_free_port_with_browser_and_real_Azure()
    {
        Assert.Equal(0, RunRecording("ui"));
        var o = RecordingUiCommand.Started!;
        Assert.Equal((0, false, false, null), (o.Port, o.NoBrowser, o.Json, o.Demo));
    }

    [Fact]
    public void Options_are_mapped_to_the_host_options()
    {
        Assert.Equal(0, RunRecording("ui", "--port", "5199", "--no-browser", "--json", "--demo=empty"));
        var o = RecordingUiCommand.Started!;
        Assert.Equal((5199, true, true, "empty"), (o.Port, o.NoBrowser, o.Json, o.Demo));
    }

    [Fact]
    public void Without_PATH_the_current_directory_is_the_default_launch_path()
    {
        Assert.Equal(0, RunRecording("ui"));
        var o = RecordingUiCommand.Started!;
        Assert.Equal((Path.GetFullPath(Directory.GetCurrentDirectory()), true), (o.Open, o.OpenIsDefault));
    }

    [Fact]
    public void An_explicit_PATH_is_opened_as_given()
    {
        var folder = Path.GetTempPath();
        Assert.Equal(0, RunRecording("ui", folder, "--no-browser"));
        var o = RecordingUiCommand.Started!;
        Assert.Equal((Path.GetFullPath(folder), false, true), (o.Open, o.OpenIsDefault, o.NoBrowser));
    }

    [Fact]
    public void Review_is_passed_to_the_host_as_a_full_path_also_in_the_demo()
    {
        var file = Path.GetTempFileName();
        try
        {
            Assert.Equal(0, RunRecording("ui", "--review", file, "--no-browser"));
            Assert.Equal(Path.GetFullPath(file), RecordingUiCommand.Started!.Review);
            Assert.Equal(0, RunRecording("ui", "--review", file, "--demo"));
            Assert.Equal((Path.GetFullPath(file), "full"), (RecordingUiCommand.Started!.Review, RecordingUiCommand.Started.Demo));
            Assert.Equal(0, RunRecording("ui"));
            Assert.Null(RecordingUiCommand.Started!.Review);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_missing_review_file_does_not_start_the_host()
    {
        Assert.NotEqual(0, RunRecording("ui", "--review", Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json")));
        Assert.Null(RecordingUiCommand.Started);
    }

    [Fact]
    public void A_missing_PATH_does_not_start_the_host()
    {
        Assert.NotEqual(0, RunRecording("ui", Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}")));
        Assert.Null(RecordingUiCommand.Started);
    }

    [Fact]
    public void Launch_path_becomes_open_arguments()
    {
        var options = new UiHostOptions { StateRoot = "/state", Open = "/repo", OpenIsDefault = true };
        Assert.Equal(
            ["--port=0", "--no-browser=False", "--json=False", "--state-root=/state", "--open=/repo", "--open-default=True"],
            AzCfg.Ui.UiHost.ToArgs(options));
    }

    [Fact]
    public void Bare_demo_means_the_full_demo_world()
    {
        Assert.Equal(0, RunRecording("ui", "--demo"));
        Assert.Equal("full", RecordingUiCommand.Started!.Demo);
    }

    [Theory]
    [InlineData("--demo=bogus")]
    [InlineData("--port=70000")]
    [InlineData("--port=-1")]
    public void Invalid_options_do_not_start_the_host(string option)
    {
        Assert.NotEqual(0, RunRecording("ui", option));
        Assert.Null(RecordingUiCommand.Started);
    }

    [Fact]
    public void Host_options_become_the_command_line_the_host_binds()
    {
        var options = new UiHostOptions { Port = 5199, NoBrowser = true, Json = true, Demo = "empty", StateRoot = "/state" };
        Assert.Equal(
            ["--port=5199", "--no-browser=True", "--json=True", "--state-root=/state", "--demo=empty"],
            AzCfg.Ui.UiHost.ToArgs(options));
    }

    [Fact]
    public void Ui_is_registered_in_the_command_tree_and_existing_commands_still_are()
    {
        // `ui` with an invalid option fails in settings validation, which proves the command is registered without starting a host.
        var app = new CommandApp(new TypeRegistrar(new ServiceCollection()));
        app.Configure(CliApp.Configure);
        Assert.NotEqual(0, app.Run(["ui", "--demo=bogus"]));
        // unknown commands are still rejected, so registration is not a catch-all
        Assert.NotEqual(0, app.Run(["no-such-command"]));
        // existing branches keep parsing (--help exits 0 without running anything)
        foreach (var existing in new[] { "init", "pull", "use", "status", "diff", "plan", "push", "edit", "promote", "ignore", "config" })
        {
            Assert.Equal(0, app.Run([existing, "--help"]));
        }
    }

    private sealed class FakeInstaller(Func<ShortcutResult> install, Func<ShortcutResult> remove) : IShortcutInstaller
    {
        public int Installs { get; private set; }

        public int Removes { get; private set; }

        public ShortcutResult Install()
        {
            Installs++;
            return install();
        }

        public ShortcutResult Remove()
        {
            Removes++;
            return remove();
        }
    }

    private sealed class ShortcutUiCommand : UiCommand
    {
        public static FakeInstaller Installer { get; set; } = new(() => new(ShortcutAction.Installed, []), () => new(ShortcutAction.NotInstalled, []));

        public static StringWriter Out { get; set; } = new();

        public static StringWriter Err { get; set; } = new();

        public static bool HostStarted { get; set; }

        protected override IShortcutInstaller CreateShortcutInstaller() => Installer;

        protected override TextWriter Output => Out;

        protected override TextWriter ErrorOutput => Err;

        protected override Task RunHostAsync(UiHostOptions options, CancellationToken cancellationToken)
        {
            HostStarted = true;
            return Task.CompletedTask;
        }
    }

    private static int RunShortcut(FakeInstaller installer, params string[] args)
    {
        (ShortcutUiCommand.Installer, ShortcutUiCommand.Out, ShortcutUiCommand.Err, ShortcutUiCommand.HostStarted) = (installer, new(), new(), false);
        var app = new CommandApp(new TypeRegistrar(new ServiceCollection()));
        app.Configure(c => c.AddCommand<ShortcutUiCommand>("ui"));
        return app.Run(["ui", .. args]);
    }

    [Fact]
    public void Install_shortcut_installs_prints_the_paths_and_does_not_start_the_host()
    {
        var installer = new FakeInstaller(() => new(ShortcutAction.Installed, ["/a/azcfg.desktop"]), () => throw new InvalidOperationException());

        Assert.Equal(0, RunShortcut(installer, "--install-shortcut"));

        Assert.Equal((1, 0, false), (installer.Installs, installer.Removes, ShortcutUiCommand.HostStarted));
        Assert.Contains("/a/azcfg.desktop", ShortcutUiCommand.Out.ToString());
    }

    [Fact]
    public void Install_shortcut_json_is_the_result_record()
    {
        var installer = new FakeInstaller(() => new(ShortcutAction.Installed, ["/a/one", "/b/two"]), () => throw new InvalidOperationException());

        Assert.Equal(0, RunShortcut(installer, "--install-shortcut", "--json"));

        Assert.Equal("""{"action":"installed","paths":["/a/one","/b/two"]}""", ShortcutUiCommand.Out.ToString().Trim());
    }

    [Fact]
    public void Removing_a_missing_shortcut_is_success_and_says_so()
    {
        var installer = new FakeInstaller(() => throw new InvalidOperationException(), () => new(ShortcutAction.NotInstalled, []));

        Assert.Equal(0, RunShortcut(installer, "--remove-shortcut"));
        Assert.Contains("nothing to remove", ShortcutUiCommand.Out.ToString());

        Assert.Equal(0, RunShortcut(installer, "--remove-shortcut", "--json"));
        Assert.Equal("""{"action":"notInstalled","paths":[]}""", ShortcutUiCommand.Out.ToString().Trim());
    }

    [Fact]
    public void A_missing_shim_exits_1_with_the_install_hint()
    {
        var installer = new FakeInstaller(() => throw new InvalidOperationException(ShortcutInstaller.MissingShimMessage), () => throw new InvalidOperationException());

        Assert.Equal(1, RunShortcut(installer, "--install-shortcut"));

        Assert.Contains("dotnet tool install -g AzCfg", ShortcutUiCommand.Err.ToString());
        Assert.Equal(string.Empty, ShortcutUiCommand.Out.ToString());
    }

    [Theory]
    [InlineData("--install-shortcut", "--remove-shortcut")]
    [InlineData("--install-shortcut", "--demo")]
    [InlineData("--remove-shortcut", "--demo=empty")]
    [InlineData("--install-shortcut", "--port=5000")]
    [InlineData("--remove-shortcut", "--no-browser")]
    [InlineData("--install-shortcut", ".")]
    public void Shortcut_options_with_anything_else_are_a_validation_error(params string[] args)
    {
        var installer = new FakeInstaller(() => new(ShortcutAction.Installed, []), () => new(ShortcutAction.Removed, []));

        Assert.NotEqual(0, RunShortcut(installer, args));

        Assert.Equal((0, 0, false), (installer.Installs, installer.Removes, ShortcutUiCommand.HostStarted));
    }
}
