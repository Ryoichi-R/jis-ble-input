using System.Security.Cryptography;
using System.Threading.Channels;
using System.Windows.Controls;
using JisBleInput.App;
using JisBleInput.Core;

internal static class XiaoConnectionChecks
{
    internal static async Task RunAsync(Action<bool, string> check)
    {
        var mouseMap = HidKeyboardMap.XiaoDescriptor.AsSpan(HidKeyboardMap.Descriptor.Length);
        byte[] relativeAxes = [0x09, 0x30, 0x09, 0x31, 0x16, 0x01, 0xF0, 0x26, 0xFF, 0x0F, 0x75, 0x10, 0x95, 0x02, 0x81, 0x06];
        check(HidKeyboardMap.XiaoDescriptor.AsSpan(0, HidKeyboardMap.Descriptor.Length).SequenceEqual(HidKeyboardMap.Descriptor)
            && mouseMap.IndexOf(relativeAxes) > 0 && mouseMap.IndexOf(new byte[] { 0x26, 0xFF, 0x7F }) < 0,
            "XIAO 0.2.2 mouse uses relative X/Y (-4095..4095) instead of the retired absolute axes");
        check(XiaoStatus.SupportedFirmware.Contains("0.2.1") && XiaoStatus.SupportedFirmware.Contains("0.2.2") && !XiaoStatus.SupportedFirmware.Contains("0.2.0"),
            "the retired absolute-pointer FW 0.2.0 is no longer accepted");
        foreach (var mismatch in new[] { "board", "firmware", "descriptor", "new-map-old-fw", "old-map-new-fw", "retired-0.2.0" })
        {
            using var channel = new ChannelFake { Mismatch = mismatch };
            using var keyboard = new XiaoSerialKeyboard(_ => channel) { Port = new("COM999", "0011223344556677") };
            try { await keyboard.StartAsync(false, CancellationToken.None); check(false, "reject incompatible board"); }
            catch (System.IO.InvalidDataException) { check(channel.Disposed && !keyboard.IsStarted, $"{mismatch} mismatch prevents ARM and closes USB"); }
        }
        using var io = new ChannelFake();
        using var connection = new XiaoSerialKeyboard(_ => io) { Port = new("COM999", "0011223344556677") };
        await connection.StartAsync(false, CancellationToken.None);
        check(!connection.UsesLocalBluetooth && connection.Hosts.Count == 1, "XIAO lists only its ready registered peer");
        connection.Select(connection.Hosts.Single().Id);
        var target = connection.Target!;
        check(connection.IsReady(target), "XIAO selected peer and generation are ready");
        await connection.BeginSendAsync(target, CancellationToken.None);
        await connection.WriteAsync([0, 0, 0x90, 0, 0, 0, 0, 0], target, CancellationToken.None);
        await connection.WriteAsync(new byte[8], target, CancellationToken.None);
        await connection.EndSendAsync(target, CancellationToken.None);
        check(io.Commands.Take(5).SequenceEqual(new[] { XiaoCommand.Hello, XiaoCommand.Arm, XiaoCommand.Report, XiaoCommand.Release, XiaoCommand.Disarm }),
            "XIAO transfer arms, sends raw usage, releases and disarms in order");
        var stopStart = io.Commands.Count;
        io.HoldReport = true;
        var sender = new StagedSender(connection, (_, _) => Task.CompletedTask);
        await connection.BeginSendAsync(target, CancellationToken.None);
        var sending = sender.SendSnapshotAsync(TextSnapshot.Create("橋"), target, new());
        await io.ReportWritten.Task.WaitAsync(TimeSpan.FromSeconds(1));
        sender.Cancel(finishCurrentWrite: true);
        check(!sending.IsCompleted && !io.Disposed, "XIAO graceful stop keeps the outstanding report's USB session alive");
        io.AcknowledgeHeldResponse();
        await sending;
        await connection.EndSendAsync(target, CancellationToken.None);
        check(connection.IsReady(target) && sender.ReleaseReportSent == true
            && io.Commands.Skip(stopStart).Where(command => command != XiaoCommand.Ping)
                .SequenceEqual(new[] { XiaoCommand.Arm, XiaoCommand.Report, XiaoCommand.Release, XiaoCommand.Disarm }),
            "XIAO stop sends release and disarm after the pending ACK and keeps the connection");
        await StateChangeStopChecksAsync(check);
        await PointerChecksAsync(check);
        using (var notReady = new ChannelFake { RejectArm = true })
        {
            var keyboard = new XiaoSerialKeyboard(_ => notReady) { Port = new("COM999", "0011223344556677") };
            var directory = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "_internal", "build-cache",
                "test-data", "xiao-arm-not-ready", Guid.NewGuid().ToString("N"));
            var window = new MainWindow(System.Runtime.InteropServices.Architecture.Arm64, false, directory, keyboardConnection: keyboard);
            try
            {
                await window.StartConnectionAsync(false);
                keyboard.Select(keyboard.Hosts.Single().Id);
                UiTestProgram.Find<TextBox>(window, "Editor").Text = "橋";
                await window.SendToAsync(keyboard.Target!).WaitAsync(TimeSpan.FromSeconds(4));
                var commands = notReady.Commands.Where(command => command is XiaoCommand.Arm or XiaoCommand.Report
                    or XiaoCommand.Release or XiaoCommand.Disarm);
                check(keyboard.IsStarted && !notReady.Disposed && commands.SequenceEqual(new[] { XiaoCommand.Arm, XiaoCommand.Disarm }),
                    "ARM NotReady preserves USB, disarms if the target is still valid, and sends no text");
            }
            finally
            {
                window.PrepareForSessionEnd();
                window.Close();
            }
        }
        foreach (var duringReport in new[] { false, true })
        {
            using var timedOut = new ChannelFake { HoldReport = duringReport, DropArm = !duringReport };
            var timeoutKeyboard = new XiaoSerialKeyboard(_ => timedOut) { Port = new("COM999", "0011223344556677") };
            var directory = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "_internal", "build-cache",
                "test-data", "xiao-timeout", Guid.NewGuid().ToString("N"));
            var window = new MainWindow(System.Runtime.InteropServices.Architecture.Arm64, false, directory, keyboardConnection: timeoutKeyboard);
            try
            {
                await timeoutKeyboard.StartAsync(false, CancellationToken.None);
                timeoutKeyboard.Select(timeoutKeyboard.Hosts.Single().Id);
                UiTestProgram.Find<TextBox>(window, "Editor").Text = "橋";
                await window.SendToAsync(timeoutKeyboard.Target!).WaitAsync(TimeSpan.FromSeconds(4));
                var message = ((Grid)window.Content).Children.OfType<StackPanel>()
                    .SelectMany(panel => panel.Children.OfType<TextBlock>()).Single(label => label.Name == "TransferMessage").Text;
                check(timedOut.Disposed && message.Contains("XIAOの応答が途絶えました")
                    && (duringReport ? message.Contains("一部入力") && message.Contains("キー解放は未確認")
                        : message.Contains("送信準備") && !message.Contains("一部入力")),
                    duringReport ? "REPORT timeout names the communication failure and possible partial input"
                        : "ARM timeout names the preparation failure without claiming partial input");
            }
            finally
            {
                window.PrepareForSessionEnd();
                window.Close();
            }
        }
        await io.ChangeAsync(5, 7 | 16 | 32 | 64);
        await connection.RefreshHostsAsync();
        check(!connection.IsReady(target), "CapsLock blocks nonzero input");
        await connection.WriteAsync(new byte[8], target, CancellationToken.None);
        check(io.Commands.Last(command => command != XiaoCommand.Ping) == XiaoCommand.Release, "CapsLock still permits zero release");
        await io.ChangeAsync(6, 7 | 16 | 64);
        await connection.RefreshHostsAsync();
        check(!connection.IsReady(target) && connection.Target!.Generation != target.Generation, "link generation invalidates a captured destination");
        var count = io.Commands.Count;
        try { await connection.WriteAsync([0, 0, 4, 0, 0, 0, 0, 0], target, CancellationToken.None); check(false, "reject stale send"); }
        catch (InvalidOperationException) { check(io.Commands.Count == count, "stale destination emits no USB report"); }
        await connection.ClearBondAsync(CancellationToken.None);
        check(connection.Target is null && io.Commands.Last(command => command != XiaoCommand.Ping) == XiaoCommand.ClearBond, "explicit clear removes selection without local radio operations");

        using (var failedStorage = new ChannelFake { FirmwarePatch = 1, FailClear = true })
        using (var updated = new XiaoSerialKeyboard(_ => failedStorage) { Port = new("COM999", "0011223344556677") })
        {
            await updated.StartAsync(false, CancellationToken.None);
            check(updated.IsStarted, "firmware 0.1.1 is accepted alongside 0.1.0");
            using var newestChannel = new ChannelFake { FirmwarePatch = 2 };
            using var newest = new XiaoSerialKeyboard(_ => newestChannel) { Port = new("COM999", "0011223344556677") };
            await newest.StartAsync(false, CancellationToken.None);
            check(newest.IsStarted, "firmware 0.1.2 is accepted");
            try { await updated.ClearBondAsync(CancellationToken.None); check(false, "storage failure must not report success"); }
            catch (System.IO.IOException error)
            {
                check(error.Message.Contains("登録ファイルを削除できません") && updated.IsStarted && !failedStorage.Disposed
                    && failedStorage.Commands.Count(command => command == XiaoCommand.ClearBond) == 1,
                    "storage failure is presented to the caller without automatic retries");
            }
        }

        using (var port = SerialPortChannel.CreatePort("COM999"))
            check(port.BaudRate == 115200 && port.BaudRate != 1200 && port.DtrEnable && port.Handshake == System.IO.Ports.Handshake.None && !port.IsOpen,
                "application USB settings are 115200bps with DTR on and never the 1200bps bootloader touch");
        check(XiaoUsbPort.Classify(@"USB\VID_2886&PID_8045&MI_00\7&1A2B&0&0000") == XiaoPortKind.Application
            && XiaoUsbPort.Classify(@"USB\VID_2886&PID_0045&MI_00\7&1A2B&0&0000") == XiaoPortKind.Bootloader
            && XiaoUsbPort.Classify(@"USB\VID_2886&PID_8044&MI_00\7&1A2B&0&0000") == XiaoPortKind.Unsupported
            && XiaoUsbPort.Classify(@"USB\VID_2886&PID_0044&MI_00\7&1A2B&0&0000") == XiaoPortKind.Unsupported
            && XiaoUsbPort.Classify(@"USB\VID_2886&PID_8046&MI_00\7&1A2B&0&0000") == XiaoPortKind.Unsupported,
            "Sense application, Sense bootloader and normal/other PIDs are classified separately");
        check(new XiaoUsbPort("COM8", "", XiaoPortKind.Bootloader).Display.Contains("書込モード")
            && new XiaoUsbPort("COM9", "", XiaoPortKind.Unsupported).Display.Contains("対象外"), "bootloader and unsupported boards are labelled, not hidden");
        var opened = 0;
        using (var bootloader = new XiaoSerialKeyboard(_ => { opened++; return new ChannelFake(); }) { Port = new("COM8", "", XiaoPortKind.Bootloader) })
        {
            try { await bootloader.StartAsync(false, CancellationToken.None); check(false, "reject bootloader port"); }
            catch (InvalidOperationException) { check(opened == 0 && !bootloader.IsStarted, "bootloader and unsupported ports are never opened"); }
        }
        using (var busy = new XiaoSerialKeyboard(_ => throw new UnauthorizedAccessException("in use")) { Port = new("COM999", "0011223344556677") })
        {
            try { await busy.StartAsync(false, CancellationToken.None); check(false, "reject busy port"); }
            catch (UnauthorizedAccessException) { check(!busy.IsStarted && busy.Target is null, "an occupied COM port leaves XIAO stopped without a destination"); }
        }
        using var unplugged = new ChannelFake();
        using var removable = new XiaoSerialKeyboard(_ => unplugged) { Port = new("COM999", "0011223344556677") };
        await removable.StartAsync(false, CancellationToken.None);
        removable.Select(removable.Hosts.Single().Id);
        var removableTarget = removable.Target!;
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        removable.Changed += () => { if (!removable.IsStarted) faulted.TrySetResult(); };
        unplugged.Unplug();
        await faulted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var beforeWrite = unplugged.Commands.Count;
        try { await removable.WriteAsync([0, 0, 4, 0, 0, 0, 0, 0], removableTarget, CancellationToken.None); check(false, "reject send after unplug"); }
        catch (InvalidOperationException) { check(!removable.IsReady(removableTarget) && removable.Target is null && unplugged.Commands.Count == beforeWrite, "USB removal stops XIAO, clears the destination and sends nothing more"); }
        await StartupDisconnectAsync(check);
        await ReconnectChecksAsync(check);
        await BoardSelectionChecksAsync(check);
    }

    // Hold the UI continuation after HELLO while the serial reader observes the unplug.
    private sealed class StartupContext : SynchronizationContext
    {
        internal TaskCompletionSource<Action> Posted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void Post(SendOrPostCallback callback, object? state) => Posted.SetResult(() => callback(state));
    }

    private static async Task StartupDisconnectAsync(Action<bool, string> check)
    {
        using var first = new ChannelFake { HoldHello = true };
        using var second = new ChannelFake();
        var channels = new Queue<ChannelFake>([first, second]);
        using var keyboard = new XiaoSerialKeyboard(_ => channels.Dequeue()) { Port = new("COM999", "0011223344556677") };
        var faulted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        keyboard.Status += status => { if (status.StartsWith("XIAO通信が終了")) faulted.TrySetResult(); };
        var context = new StartupContext();
        var previous = SynchronizationContext.Current;
        Task starting;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            starting = keyboard.StartAsync(false, CancellationToken.None);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }

        first.AcknowledgeHeldResponse();
        var resume = await context.Posted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        first.Unplug();
        await faulted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        resume();
        try { await starting; check(false, "unplug during startup rejects the closed link"); }
        catch (System.IO.IOException) { check(!keyboard.IsStarted && first.Disposed, "late HELLO continuation leaves the lost link stopped"); }
        await keyboard.StartAsync(false, CancellationToken.None);
        check(keyboard.IsStarted && channels.Count == 0, "startup after unplug opens a new session");
    }

    private static async Task<bool> UntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 300 && !condition(); attempt++)
        {
            await Task.Delay(10);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        return condition();
    }

    private static async Task PointerChecksAsync(Action<bool, string> check)
    {
        foreach (var scenario in new[] { "Japanese", "ASCII", "disabled", "disabledBoot", "prepare", "legacy", "reject", "stop", "disconnect", "boot", "invalid" })
        {
            using var channel = new ChannelFake
            {
                Composite = scenario != "legacy", Boot = scenario is "boot" or "disabledBoot",
                RejectPark = scenario == "reject", HoldPark = scenario is "stop" or "disconnect"
            };
            var keyboard = new XiaoSerialKeyboard(_ => channel) { Port = new("COM999", "0011223344556677") };
            var directory = System.IO.Path.Combine(Environment.CurrentDirectory, "_internal", "build-cache", "test-data",
                "xiao-pointer", Guid.NewGuid().ToString("N"));
            var window = new MainWindow(System.Runtime.InteropServices.Architecture.Arm64, false, directory, keyboardConnection: keyboard);
            try
            {
                await window.StartConnectionAsync(false);
                keyboard.Select(keyboard.Hosts.Single().Id);
                UiTestProgram.Find<ComboBox>(window, "InputMode").SelectedIndex = scenario == "ASCII" ? 1 : 0;
                UiTestProgram.Find<TextBox>(window, "Editor").Text = scenario switch { "ASCII" => "AB", "invalid" => "", _ => "橋橋" };
                if (scenario is "disabled" or "disabledBoot")
                {
                    window.Show();
                    window.OpenSettings();
                    var settings = window.OwnedWindows.Cast<System.Windows.Window>().Single();
                    var toggle = UiTestProgram.Find<CheckBox>(settings, "XiaoAutoPark");
                    check(toggle.IsChecked == true && toggle.IsEnabled, "pointer setting defaults to enabled");
                    toggle.IsChecked = false;
                    var store = new TransportPreferencesStore(System.IO.Path.Combine(directory, "transport-preferences.json"));
                    check(!store.Load().AutoParkPointer, "disabled pointer preference persists");
                    settings.Close();
                }
                var sending = window.SendToAsync(keyboard.Target!, prepareOnly: scenario == "prepare");
                if (channel.HoldPark)
                {
                    await channel.ReportWritten.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    check(!channel.Commands.Contains(XiaoCommand.Report), "no keyboard input before mouse ACK");
                    if (scenario == "stop")
                        UiTestProgram.Find<Button>(window, "StopButton").RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                    else
                    {
                        await channel.ChangeAsync(6, 64);
                        check(await UntilAsync(() => !keyboard.HasConnectedHost), "disconnected before pointer acknowledgement");
                    }
                    if (scenario == "stop")
                        check(await UntilAsync(() => channel.Commands.Contains(XiaoCommand.Disarm)),
                            "stop issues DISARM before the pending movement replies");
                    channel.AcknowledgeHeldResponse(XiaoResult.Rejected);
                }
                await sending.WaitAsync(TimeSpan.FromSeconds(5));
                var commands = channel.Commands.Where(c => c != XiaoCommand.Ping).ToArray();
                if (scenario == "stop")
                    check(commands.Count(c => c == XiaoCommand.Disarm) == 1 && keyboard.IsStarted, "stop drains replies without double disarm or disconnect");
                var parks = commands.Count(c => c == XiaoCommand.ParkPointer);
                check(!channel.NonemptyPark, "parking command never contains buttons or coordinates");
                switch (scenario)
                {
                    case "Japanese":
                    case "ASCII":
                        check(parks == 1 && Array.IndexOf(commands, XiaoCommand.ParkPointer) == Array.IndexOf(commands, XiaoCommand.Arm) + 1
                            && Array.IndexOf(commands, XiaoCommand.Report) == Array.IndexOf(commands, XiaoCommand.ParkPointer) + 1
                            && channel.FirstKeyAfterPark >= TimeSpan.FromMilliseconds(290) && commands[^1] == XiaoCommand.Disarm,
                            $"{scenario} waits for one pointer move and settling time before the first key");
                        break;
                    case "disabled":
                    case "disabledBoot":
                    case "prepare":
                    case "legacy":
                        check(parks == 0 && commands.Contains(XiaoCommand.Report), $"{scenario} sends keys without pointer motion");
                        break;
                    case "invalid":
                        check(parks == 0 && !commands.Contains(XiaoCommand.Arm), "empty text has no side effects");
                        break;
                    default:
                        check(parks == (scenario == "boot" ? 0 : 1) && !commands.Contains(XiaoCommand.Report)
                            && (scenario == "disconnect" || commands[^1] == XiaoCommand.Disarm),
                            $"{scenario} blocks all text and never retries the movement");
                        break;
                }
            }
            finally
            {
                window.PrepareForSessionEnd();
                window.Close();
            }
        }
    }

    private static async Task StateChangeStopChecksAsync(Action<bool, string> check)
    {
        foreach (var disconnect in new[] { false, true })
        {
            using var channel = new ChannelFake { HoldReport = true };
            var keyboard = new XiaoSerialKeyboard(_ => channel) { Port = new("COM999", "0011223344556677") };
            var directory = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "_internal", "build-cache",
                "test-data", "xiao-state-stop", Guid.NewGuid().ToString("N"));
            var window = new MainWindow(System.Runtime.InteropServices.Architecture.Arm64, false, directory, keyboardConnection: keyboard);
            try
            {
                await window.StartConnectionAsync(false);
                keyboard.Select(keyboard.Hosts.Single().Id);
                var message = ((Grid)window.Content).Children.OfType<StackPanel>()
                    .SelectMany(panel => panel.Children.OfType<TextBlock>()).Single(label => label.Name == "TransferMessage");
                UiTestProgram.Find<TextBox>(window, "Editor").Text = "橋";
                var sending = window.SendToAsync(keyboard.Target!);
                await channel.ReportWritten.Task.WaitAsync(TimeSpan.FromSeconds(1));
                await channel.ChangeAsync(disconnect ? 6u : 5u, disconnect ? (byte)(1 | 64) : (byte)(7 | 16 | 32 | 64));
                check(await UntilAsync(() => message.Text.Contains("接続先またはキー状態が変わりました"))
                    && !sending.IsCompleted && !channel.Disposed,
                    "XIAO state changes stop scheduling without cancelling an outstanding report");
                channel.AcknowledgeHeldResponse(XiaoResult.Rejected);
                await sending.WaitAsync(TimeSpan.FromSeconds(4));
                var commands = channel.Commands.Where(command => command is XiaoCommand.Arm or XiaoCommand.Report
                    or XiaoCommand.Release or XiaoCommand.Disarm);
                var expected = disconnect ? new[] { XiaoCommand.Arm, XiaoCommand.Report }
                    : new[] { XiaoCommand.Arm, XiaoCommand.Report, XiaoCommand.Release, XiaoCommand.Disarm };
                check(keyboard.IsStarted && !channel.Disposed && commands.SequenceEqual(expected),
                    disconnect ? "BLE generation change preserves USB without writing to a stale destination"
                        : "CapsLock change preserves USB and releases and disarms the captured recipient");
                await keyboard.RefreshHostsAsync();
            }
            finally
            {
                window.PrepareForSessionEnd();
                window.Close();
            }
        }
    }

    private static async Task ReconnectChecksAsync(Action<bool, string> check)
    {
        var board = new XiaoUsbPort("COM999", "0011223344556677");
        foreach (var optOut in new[] { true, false })
        {
            var directory = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "_internal", "build-cache",
                "test-data", "xiao-reconnect", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            if (optOut) System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "connection-preferences.json"),
                "{\"Version\":1,\"AutoReconnect\":false,\"PeerHash\":null}");
            var channels = new List<ChannelFake>();
            var keyboard = new XiaoSerialKeyboard(_ =>
            {
                var channel = new ChannelFake { Mismatch = channels.Count >= 2 ? "firmware" : null };
                channels.Add(channel);
                return channel;
            }) { Port = board };
            var window = new MainWindow(System.Runtime.InteropServices.Architecture.Arm64, false, directory, keyboardConnection: keyboard) { DiscoverPorts = () => [board] };
            try
            {
                await window.StartConnectionAsync(newPairing: !optOut);
                if (!optOut)
                {
                    var message = ((Grid)window.Content).Children.OfType<StackPanel>()
                        .SelectMany(panel => panel.Children.OfType<TextBlock>()).Single(label => label.Name == "TransferMessage");
                    check(keyboard.IsStarted && message.Text.Contains("USB接続済み") && message.Text.Contains("登録済み")
                        && !channels[0].Commands.Contains(XiaoCommand.PairingOpen),
                        "adding a PC on a bonded XIAO reports the existing USB link and keeps it available for reconnection");
                }
                var hosts = ((Grid)window.Content).Children.OfType<Grid>().SelectMany(grid => grid.Children.OfType<ComboBox>())
                    .Single(box => box.Name == "Hosts");
                await UntilAsync(() => hosts.Items.Count == 1);
                var id = keyboard.Hosts.Single().Id;
                hosts.SelectedValue = id;
                check(keyboard.Target?.Id == id, "choosing the XIAO destination in the selector selects it");
                if (optOut)
                {
                    await channels[0].ChangeAsync(6, 1 | 64);
                    check(await UntilAsync(() => keyboard.Target is null), "a link drop clears the XIAO destination");
                    await channels[0].ChangeAsync(7, 7 | 16 | 64);
                    check(await UntilAsync(() => keyboard.Target?.Id == id),
                        "the destination chosen in this run returns after a link drop even with startup waiting disabled");
                }
                channels[0].Unplug();
                check(await UntilAsync(() => !keyboard.IsStarted), "USB removal stops the XIAO link shown in the window");
                await window.TryReconnectXiaoAsync();
                if (optOut)
                {
                    await Task.Delay(100);
                    check(!keyboard.IsStarted && channels.Count == 1, "disabling automatic connection also disables automatic USB reconnection");
                    continue;
                }
                check(await UntilAsync(() => keyboard.IsStarted && keyboard.Target?.Id == id) && channels.Count == 2,
                    "a lost XIAO USB link is reopened automatically and the chosen destination returns");
                check(channels[1].Commands[0] == XiaoCommand.Hello
                    && !channels[1].Commands.Any(command => command is XiaoCommand.Arm or XiaoCommand.Report),
                    "automatic USB reconnection starts a new session without arming or resending keys");
                channels[1].Unplug();
                await UntilAsync(() => !keyboard.IsStarted);
                await window.TryReconnectXiaoAsync();
                check(await UntilAsync(() => channels.Count == 3 && channels[2].Disposed) && !keyboard.IsStarted,
                    "an unsupported board is rejected during automatic reconnection");
                await window.TryReconnectXiaoAsync();
                await Task.Delay(100);
                check(channels.Count == 3, "automatic reconnection stops after a non-transient rejection");
            }
            finally
            {
                window.PrepareForSessionEnd();
                window.Close();
            }
        }
    }

    private static async Task BoardSelectionChecksAsync(Action<bool, string> check)
    {
        var boardA = new XiaoUsbPort("COM999", "0011223344556677");
        var boardB = new XiaoUsbPort("COM998", "0011223344556678");
        var directory = System.IO.Path.Combine(Environment.CurrentDirectory, "_internal", "build-cache",
            "test-data", "board-selection", Guid.NewGuid().ToString("N"));
        new TransportPreferencesStore(System.IO.Path.Combine(directory, "transport-preferences.json"))
            .Save(new(Method: ConnectionMethod.XiaoUsb, BoardHash: boardA.Hash));
        var ports = new List<XiaoUsbPort> { boardB };
        var opened = new List<XiaoUsbPort>();
        ChannelFake? channel = null;
        var keyboard = new XiaoSerialKeyboard(port =>
        {
            opened.Add(port);
            return channel = new ChannelFake { BoardSerial = port.Serial };
        });
        var window = new MainWindow(System.Runtime.InteropServices.Architecture.Arm64, true, directory,
            keyboardConnection: keyboard)
        { DiscoverPorts = () => ports.ToArray() };
        try
        {
            window.Show();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await window.TryReconnectXiaoAsync();
            check(opened.Count == 0, "startup never substitutes another board for an absent saved board");
            ports.Add(boardA);
            await window.TryReconnectXiaoAsync();
            check(opened.SequenceEqual([boardA]) && keyboard.IsStarted, "a saved board arriving after startup connects");
            channel!.Unplug();
            check(await UntilAsync(() => !keyboard.IsStarted), "board A disconnects before manual board selection");
            window.OpenSettings();
            var chooser = UiTestProgram.Find<ComboBox>(window.OwnedWindows.Cast<System.Windows.Window>().Single(), "XiaoPorts");
            chooser.SelectedItem = boardB;
            await window.TryReconnectXiaoAsync();
            check(keyboard.Port == boardB && Equals(chooser.SelectedItem, boardB) && opened.Count == 1,
                "a timer never replaces a new manual board choice with the previous board");
            await window.StartConnectionAsync(false);
            channel!.Unplug();
            check(await UntilAsync(() => !keyboard.IsStarted), "manually connected board B disconnects");
            await window.TryReconnectXiaoAsync();
            check(opened.SequenceEqual([boardA, boardB, boardB]) && keyboard.IsStarted
                && !channel!.Commands.Any(command => command is XiaoCommand.Arm or XiaoCommand.Report),
                "after manual confirmation only board B reconnects, without sending keys");
        }
        finally
        {
            window.PrepareForSessionEnd();
            window.Close();
        }
    }

    private sealed class ChannelFake : IXiaoChannel
    {
        private readonly Channel<byte[]> input = Channel.CreateUnbounded<byte[]>();
        private Guid session;
        private uint generation = 5;
        private byte flags = 7 | 16 | 64;
        private byte[]? heldReply;
        public string BoardSerial { get; init; } = "0011223344556677";
        public string? Mismatch { get; init; }
        public byte FirmwarePatch { get; init; }
        public bool FailClear { get; init; }
        public bool HoldHello { get; init; }
        public bool HoldReport { get; set; }
        public bool DropArm { get; init; }
        public bool RejectArm { get; init; }
        public bool Composite { get; init; }
        public bool Boot { get; init; }
        public bool RejectPark { get; init; }
        public bool HoldPark { get; init; }
        public bool NonemptyPark { get; private set; }
        private readonly System.Diagnostics.Stopwatch parkTimer = new();
        public TimeSpan? FirstKeyAfterPark { get; private set; }
        public TaskCompletionSource ReportWritten { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Disposed { get; private set; }
        public List<XiaoCommand> Commands { get; } = [];
        private byte[] State()
        {
            var state = new byte[57];
            "JBI1"u8.CopyTo(state); state[4] = flags; state[5] = 1;
            Convert.FromHexString(Mismatch == "board" ? "0011223344556678" : BoardSerial).CopyTo(state, 6);
            state[14] = 1;
            if (Boot) state[5] = 0;
            SHA256.HashData(Composite || Mismatch == "new-map-old-fw" ? HidKeyboardMap.XiaoDescriptor : HidKeyboardMap.Descriptor).CopyTo(state, 22);
            if (Mismatch == "descriptor") state[22] ^= 1;
            state[55] = Composite || Mismatch == "old-map-new-fw" ? (byte)2 : (byte)1;
            // Composite boards report the current 0.2.2; "retired-0.2.0" is the withdrawn absolute-pointer build.
            if (Mismatch == "retired-0.2.0") state[55] = 2;
            state[56] = Mismatch == "firmware" ? (byte)9 : Mismatch == "retired-0.2.0" ? (byte)0 : Composite ? (byte)2 : FirmwarePatch;
            return state;
        }
        public async Task<int> ReadAsync(byte[] buffer, CancellationToken cancellation)
        {
            var bytes = await input.Reader.ReadAsync(cancellation).ConfigureAwait(false); bytes.CopyTo(buffer, 0); return bytes.Length;
        }
        public Task WriteAsync(byte[] buffer, CancellationToken cancellation)
        {
            var request = XiaoProtocol.Decode(buffer.AsSpan(0, buffer.Length - 1)); session = request.Session;
            Commands.Add((XiaoCommand)request.Command);
            if (request.Command == (byte)XiaoCommand.ParkPointer)
            {
                NonemptyPark |= request.Payload.Length != 0;
                parkTimer.Restart();
            }
            if (request.Command == (byte)XiaoCommand.Report && parkTimer.IsRunning) FirstKeyAfterPark ??= parkTimer.Elapsed;
            if (DropArm && request.Command == (byte)XiaoCommand.Arm) return Task.CompletedTask;
            var response = (XiaoCommand)request.Command switch
            {
                XiaoCommand.Arm when RejectArm => [(byte)XiaoResult.NotReady],
                XiaoCommand.ParkPointer when RejectPark => [(byte)XiaoResult.NotReady],
                XiaoCommand.ClearBond when FailClear => [(byte)XiaoResult.StorageFailed],
                _ => new byte[] { 0 }.Concat(State()).ToArray()
            };
            var encoded = XiaoProtocol.Encode(new((byte)(request.Command | 0x80), session, request.Sequence, generation, response));
            if ((HoldReport && request.Command == (byte)XiaoCommand.Report) || (HoldHello && request.Command == (byte)XiaoCommand.Hello)
                || (HoldPark && request.Command == (byte)XiaoCommand.ParkPointer))
            {
                heldReply = encoded;
                ReportWritten.TrySetResult();
            }
            else input.Writer.TryWrite(encoded);
            return Task.CompletedTask;
        }
        public void AcknowledgeHeldResponse(XiaoResult result = XiaoResult.Success)
        {
            HoldReport = false;
            var encoded = heldReply ?? throw new InvalidOperationException("No response is waiting.");
            heldReply = null;
            if (result != XiaoResult.Success)
            {
                var response = XiaoProtocol.Decode(encoded.AsSpan(0, encoded.Length - 1));
                encoded = XiaoProtocol.Encode(response with { Generation = generation, Payload = [(byte)result] });
            }
            input.Writer.TryWrite(encoded);
        }
        public Task ChangeAsync(uint nextGeneration, byte nextFlags)
        {
            generation = nextGeneration; flags = nextFlags;
            input.Writer.TryWrite(XiaoProtocol.Encode(new(0xf0, session, 0, generation, State())));
            return Task.CompletedTask;
        }
        public void Unplug() => input.Writer.TryComplete(new System.IO.IOException("synthetic USB removal"));
        public void Dispose() { Disposed = true; input.Writer.TryComplete(); }
    }
}
