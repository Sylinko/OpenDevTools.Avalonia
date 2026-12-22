using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Logging;
using Avalonia.Media;
using OpenDevTools.Avalonia.Internals;
using OpenDevTools.Avalonia.Services;
using OpenDevTools.Avalonia.Services.Console;

namespace OpenDevTools.Avalonia.Tests.Services;

[TestFixture]
[NonParallelizable]
public class ConsoleLogCollectorTests
{
    private static DevToolsSettingsService CreateInMemorySettings(ConsoleOptions? consoleOptions = null) =>
        new(
            new DevToolsOptions
            {
                PersistSettings = false,
                Console = consoleOptions ?? new ConsoleOptions
                {
                    CaptureAvaloniaLogger = false,
                    CaptureSystemTrace = false,
                    CaptureStandardOutput = false,
                    CaptureUnobservedTaskExceptions = false,
                },
            });

    [Test]
    public void RingBuffer_EvictsOldest_ResizesPreservingNewest_AndSupportsIncrementalDelta()
    {
        using var settings = CreateInMemorySettings(
            new ConsoleOptions
            {
                MaxLogCount = 100,
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                MaxLogCount = 100,
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        for (var i = 1; i <= 125; i++)
        {
            collector.Log(DevToolsLogLevel.Information, $"msg-{i}");
        }

        Assert.That(collector.Count, Is.EqualTo(100));
        Assert.That(collector.DroppedCount, Is.EqualTo(25));

        var snapshot = new List<DevToolsLogRecord>();
        collector.CopySnapshot(snapshot, out var latestSeq);
        Assert.That(snapshot.Count, Is.EqualTo(100));
        Assert.That(snapshot[0].Message, Is.EqualTo("msg-26"));
        Assert.That(snapshot[^1].Message, Is.EqualTo("msg-125"));
        Assert.That(latestSeq, Is.EqualTo(125));

        // Incremental delta after seq 125 returns empty with no reset.
        Span<int> counts = stackalloc int[6];
        Span<long> maxEvicted = stackalloc long[6];
        collector.CopySince(latestSeq, snapshot, counts, maxEvicted, out _, out var latestAfterEmpty, out var resetEmpty);
        Assert.That(resetEmpty, Is.False);
        Assert.That(snapshot, Is.Empty);
        Assert.That(latestAfterEmpty, Is.EqualTo(125));
        Assert.That(maxEvicted[(int)DevToolsLogLevel.Information], Is.EqualTo(25));

        // Append 3 items of other levels and read delta: none of the 100 Information logs are evicted.
        collector.Log(DevToolsLogLevel.Warning, "msg-126");
        collector.Log(DevToolsLogLevel.Error, "msg-127");
        collector.Log(DevToolsLogLevel.Debug, "msg-128");
        collector.CopySince(latestSeq, snapshot, counts, maxEvicted, out _, out var latestAfterAdd, out var resetAdd);
        Assert.That(resetAdd, Is.False);
        Assert.That(maxEvicted[(int)DevToolsLogLevel.Information], Is.EqualTo(25));
        Assert.That(maxEvicted[(int)DevToolsLogLevel.Warning], Is.EqualTo(0));
        Assert.That(latestAfterAdd, Is.EqualTo(128));
        Assert.That(snapshot.Select(static r => r.Message), Is.EqualTo(new[] { "msg-126", "msg-127", "msg-128" }));

        // Clear resets buffer and forces reset for non-zero cursor.
        collector.Clear();
        Assert.That(collector.Count, Is.EqualTo(0));
        collector.CopySince(latestAfterAdd, snapshot, counts, maxEvicted, out _, out _, out var resetCleared);
        Assert.That(resetCleared, Is.True);
        Assert.That(snapshot, Is.Empty);

        // New write after Clear still forces reset when cursor <= _lastClearSequenceId.
        collector.Log(DevToolsLogLevel.Information, "post-clear");
        collector.CopySince(latestAfterAdd, snapshot, counts, maxEvicted, out _, out _, out var resetPostClear);
        Assert.That(resetPostClear, Is.True);
        Assert.That(snapshot.Select(static r => r.Message), Is.EqualTo(new[] { "post-clear" }));
    }

    [Test]
    public void PerLevelRings_IsolateEviction_PreserveChronologicalOrder_AndResizeIndependently()
    {
        var opts = new ConsoleOptions
        {
            MaxLogCount = 100,
            CaptureAvaloniaLogger = false,
            CaptureSystemTrace = false,
            CaptureStandardOutput = false,
            CaptureUnobservedTaskExceptions = false,
            GroupConsecutiveDuplicates = true,
        };
        using var settings = CreateInMemorySettings(opts);
        using var collector = new ConsoleLogCollectorService(settings, opts);

        for (var i = 1; i <= 5; i++)
        {
            collector.Log(DevToolsLogLevel.Information, $"inf-{i}");
        }

        for (var i = 1; i <= 3; i++)
        {
            collector.Log(DevToolsLogLevel.Warning, $"wrn-{i}");
        }

        for (var i = 1; i <= 2; i++)
        {
            collector.Log(DevToolsLogLevel.Error, $"err-{i}");
        }

        collector.Log(DevToolsLogLevel.Fatal, "ftl-1");

        // Flood 350 Verbose entries: higher levels must remain 100% untouched.
        for (var i = 1; i <= 350; i++)
        {
            collector.Log(DevToolsLogLevel.Verbose, $"vrb-{i}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(collector.Count, Is.EqualTo(111));
            Assert.That(collector.DroppedCount, Is.EqualTo(250));
        });

        var snapshot = new List<DevToolsLogRecord>();
        collector.CopySnapshot(snapshot, out var latestSeq);
        Assert.That(snapshot, Has.Count.EqualTo(111));
        Assert.That(
            snapshot.Take(11).Select(static r => r.Message),
            Is.EqualTo(
                new[]
                {
                    "inf-1", "inf-2", "inf-3", "inf-4", "inf-5",
                    "wrn-1", "wrn-2", "wrn-3",
                    "err-1", "err-2",
                    "ftl-1",
                }));
        Assert.That(snapshot[11].Message, Is.EqualTo("vrb-251"));
        Assert.That(snapshot[^1].Message, Is.EqualTo("vrb-350"));
        for (var i = 1; i < snapshot.Count; i++)
        {
            Assert.That(snapshot[i].SequenceId, Is.GreaterThan(snapshot[i - 1].SequenceId));
        }

        // Coalesce tail Verbose, then interleave Information: CopySince must return updatedTail AND new INF.
        collector.Log(DevToolsLogLevel.Verbose, "vrb-350");
        collector.Log(DevToolsLogLevel.Information, "inf-6");
        var counts = new int[6];
        var maxEvicted = new long[6];
        collector.CopySince(latestSeq, snapshot, counts, maxEvicted, out var updatedTail, out _, out var requiresReset);
        Assert.Multiple(() =>
        {
            Assert.That(requiresReset, Is.False);
            Assert.That(updatedTail, Is.Not.Null);
            Assert.That(updatedTail?.RepeatCount, Is.EqualTo(2));
            Assert.That(snapshot.Select(static r => r.Message), Is.EqualTo(new[] { "inf-6" }));
            Assert.That(counts[(int)DevToolsLogLevel.Verbose], Is.EqualTo(100));
            Assert.That(counts[(int)DevToolsLogLevel.Information], Is.EqualTo(6));
        });

        // Verify per-level resize applies to each ring independently.
        collector.MaxCount = DevToolsSettingsService.MinConsoleMaxLogCount;
        Assert.That(collector.MaxCount, Is.EqualTo(DevToolsSettingsService.MinConsoleMaxLogCount));
        collector.CopySnapshot(snapshot, out _);
        Assert.That(snapshot.Count(static r => r.Level == DevToolsLogLevel.Information), Is.EqualTo(6));
    }

    [Test]
    public void Coalescing_MergesConsecutiveIdenticalRecords_KeepsNonConsecutiveSeparate_AndExportsRepeatCount()
    {
        using var settings = CreateInMemorySettings(
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
                GroupConsecutiveDuplicates = true,
            });
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
                GroupConsecutiveDuplicates = true,
            });

        var t0 = DateTimeOffset.UtcNow;
        var props = new[] { new KeyValuePair<string, object?>("k", "v") };
        collector.Write(
            new DevToolsLogRecord
            {
                Timestamp = t0, Level = DevToolsLogLevel.Verbose, Source = "Avalonia", Category = "Visual", Message = "Detached", Properties = props
            });
        collector.Write(
            new DevToolsLogRecord
            {
                Timestamp = t0.AddMilliseconds(5), Level = DevToolsLogLevel.Verbose, Source = "Avalonia", Category = "Visual", Message = "Detached",
                Properties = props
            });
        collector.Write(
            new DevToolsLogRecord
            {
                Timestamp = t0.AddMilliseconds(9), Level = DevToolsLogLevel.Verbose, Source = "Avalonia", Category = "Visual", Message = "Detached",
                Properties = props
            });
        collector.Write(
            new DevToolsLogRecord { Timestamp = t0.AddMilliseconds(12), Level = DevToolsLogLevel.Information, Source = "App", Message = "Other" });
        collector.Write(
            new DevToolsLogRecord
            {
                Timestamp = t0.AddMilliseconds(15), Level = DevToolsLogLevel.Verbose, Source = "Avalonia", Category = "Visual", Message = "Detached",
                Properties = props
            });

        var snapshot = new List<DevToolsLogRecord>();
        collector.CopySnapshot(snapshot, out _);
        Assert.That(snapshot, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            Assert.That(collector.TotalCapturedCount, Is.EqualTo(5));
            Assert.That(snapshot[0].RepeatCount, Is.EqualTo(3));
            Assert.That(snapshot[0].LastTimestamp, Is.EqualTo(t0.AddMilliseconds(9)));
            Assert.That(snapshot[1].RepeatCount, Is.EqualTo(1));
            Assert.That(snapshot[2].RepeatCount, Is.EqualTo(1));
        });

        var md = ConsoleLogExporter.ExportFilteredAsMarkdown(snapshot);
        Assert.That(md, Does.Contain("(×3)"));

        var text = ConsoleLogExporter.ExportSingleAsText(snapshot[0]);
        Assert.That(text, Does.Contain("Repeat: ×3"));

        var json = ConsoleLogExporter.ExportSingleAsJson(snapshot[0]);
        using var parsed = JsonDocument.Parse(json);
        Assert.That(parsed.RootElement.GetProperty("repeatCount").GetInt32(), Is.EqualTo(3));
        Assert.That(parsed.RootElement.TryGetProperty("lastTimestamp", out _), Is.True);
    }

    [Test]
    public void Coalescing_Disabled_KeepsEveryRecordSeparate()
    {
        var opts = new ConsoleOptions
        {
            CaptureAvaloniaLogger = false,
            CaptureSystemTrace = false,
            CaptureStandardOutput = false,
            CaptureUnobservedTaskExceptions = false,
            GroupConsecutiveDuplicates = false,
        };
        using var settings = CreateInMemorySettings(opts);
        using var collector = new ConsoleLogCollectorService(settings, opts);

        collector.Log(DevToolsLogLevel.Verbose, "Detached", source: "Avalonia", category: "Visual");
        collector.Log(DevToolsLogLevel.Verbose, "Detached", source: "Avalonia", category: "Visual");
        collector.Log(DevToolsLogLevel.Verbose, "Detached", source: "Avalonia", category: "Visual");

        Assert.That(collector.Count, Is.EqualTo(3));
        var snapshot = new List<DevToolsLogRecord>();
        collector.CopySnapshot(snapshot, out _);
        Assert.That(snapshot.All(static r => r.RepeatCount == 1), Is.True);
    }

    [Test]
    public void Write_IgnoresRecordsWhenShouldCaptureIsFalse()
    {
        var opts = new ConsoleOptions
        {
            CaptureOnAttach = false,
            CaptureAvaloniaLogger = false,
            CaptureSystemTrace = false,
            CaptureStandardOutput = false,
            CaptureUnobservedTaskExceptions = false,
        };
        using var settings = CreateInMemorySettings(opts);
        using var collector = new ConsoleLogCollectorService(settings, opts);

        collector.Log(DevToolsLogLevel.Information, "dropped-while-closed");
        Assert.Multiple(() =>
        {
            Assert.That(collector.ShouldCapture, Is.False);
            Assert.That(collector.Count, Is.EqualTo(0));
        });

        collector.SetDevToolsWindowOpen(true);
        collector.Log(DevToolsLogLevel.Information, "captured-while-open");
        Assert.Multiple(() =>
        {
            Assert.That(collector.ShouldCapture, Is.True);
            Assert.That(collector.Count, Is.EqualTo(1));
        });
    }

    [Test]
    public void Write_IsThreadSafeUnderConcurrentIngestion()
    {
        var opts = new ConsoleOptions
        {
            MaxLogCount = 300,
            CaptureAvaloniaLogger = false,
            CaptureSystemTrace = false,
            CaptureStandardOutput = false,
            CaptureUnobservedTaskExceptions = false,
        };
        using var settings = CreateInMemorySettings(opts);
        using var collector = new ConsoleLogCollectorService(settings, opts);

        var targetCollector = collector;
        Parallel.For(
            0,
            2_400,
            i =>
            {
                targetCollector.Log(
                    (DevToolsLogLevel)(i % 6),
                    $"concurrent-{i}",
                    properties: [new KeyValuePair<string, object?>("index", i)]);
            });

        Assert.That(collector.Count, Is.EqualTo(1_800));
        Assert.That(collector.TotalCapturedCount, Is.EqualTo(2_400));
        Assert.That(collector.DroppedCount, Is.EqualTo(600));
    }

    [Test]
    public void AvaloniaLoggerLogSource_TeesAndRestoresSink_FiltersDevTools_AndExtractsStructuredData()
    {
        var originalSink = Logger.Sink;
        var forwarded = new List<(LogEventLevel Level, string Area, string Message)>();
        var previousSink = new RecordingLogSink((level, area, msg) => forwarded.Add((level, area, msg)));
        Logger.Sink = previousSink;

        try
        {
            using var settings = CreateInMemorySettings();
            using var collector = new ConsoleLogCollectorService(
                settings,
                new ConsoleOptions
                {
                    CaptureAvaloniaLogger = false,
                    CaptureSystemTrace = false,
                    CaptureStandardOutput = false,
                    CaptureUnobservedTaskExceptions = false,
                });

            using var source = new AvaloniaLoggerLogSource();
            source.Start(collector);

            Assert.That(source.IsRunning, Is.True);
            Assert.That(Logger.Sink, Is.Not.SameAs(previousSink));

            // Below MinLevel: forwarded to previous sink, not collected.
            Logger.TryGet(LogEventLevel.Information, "Binding")?.Log(null, "info-msg");
            Assert.That(forwarded, Has.Count.EqualTo(1));
            Assert.That(collector.Count, Is.EqualTo(0));

            // Live MinLevel lowering takes effect immediately.
            source.MinLevel = DevToolsLogLevel.Information;
            var sampleEx = new InvalidOperationException("boom");
            var hostVisual = new FakeHostElement();
            Logger.TryGet(LogEventLevel.Warning, "Layout")
                ?.Log(
                    hostVisual,
                    "Measure failed for {ControlName} after {Attempts} tries: {Error}",
                    "SubmitButton",
                    3,
                    sampleEx);

            // DevTools root logs must be ignored.
            Logger.TryGet(LogEventLevel.Error, "Visual")?.Log(new FakeDevToolsRoot(), "internal-devtools-error");

            var records = new List<DevToolsLogRecord>();
            collector.CopySnapshot(records, out _);
            Assert.That(records, Has.Count.EqualTo(1));
            var captured = records[0];
            Assert.Multiple(() =>
            {
                Assert.That(captured.Source, Is.EqualTo("Avalonia"));
                Assert.That(captured.Category, Is.EqualTo("Layout"));
                Assert.That(captured.Level, Is.EqualTo(DevToolsLogLevel.Warning));
                Assert.That(captured.Message, Is.EqualTo("Measure failed for SubmitButton after 3 tries: System.InvalidOperationException: boom"));
                Assert.That(captured.Exception, Is.SameAs(sampleEx));
                Assert.That(captured.Properties, Is.Not.Null);
                Assert.That(captured.Properties?.Any(p => p.Key == "ControlName" && Equals(p.Value, "SubmitButton")), Is.True);
                Assert.That(captured.Properties?.Any(p => p.Key == "Attempts" && Equals(p.Value, 3)), Is.True);
                Assert.That(captured.VisualSource, Is.Not.Null);
            });

            source.Stop();
            Assert.That(Logger.Sink, Is.SameAs(previousSink));
        }
        finally
        {
            Logger.Sink = originalSink;
        }
    }

    [Test]
    public void SystemTraceLogSource_CapturesLevels_GuardsReentrancy_AndRemovesListener()
    {
        var initialCount = Trace.Listeners.Count;
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        using var traceSource = new SystemTraceLogSource();
        var reentered = false;
        collector.LogsChanged += (_, _) =>
        {
            if (!reentered)
            {
                reentered = true;
                Trace.TraceWarning("nested-warning-must-not-recurse");
            }
        };

        traceSource.Start(collector);
        Assert.That(Trace.Listeners.Count, Is.EqualTo(initialCount + 1));

        Trace.Write("hello ");
        Trace.WriteLine("world");
        Trace.TraceWarning("careful-now");
        Trace.TraceError("something-broke");

        var records = new List<DevToolsLogRecord>();
        collector.CopySnapshot(records, out _);
        Assert.That(records.Any(r => r.Source == "Trace" && r.Message == "hello world" && r.Level == DevToolsLogLevel.Information), Is.True);
        Assert.That(records.Any(r => r.Source == "Trace" && r.Message == "careful-now" && r.Level == DevToolsLogLevel.Warning), Is.True);
        Assert.That(records.Any(r => r.Source == "Trace" && r.Message == "something-broke" && r.Level == DevToolsLogLevel.Error), Is.True);
        Assert.That(records.Any(r => r.Message.Contains("nested-warning-must-not-recurse", StringComparison.Ordinal)), Is.False);

        traceSource.Stop();
        Assert.That(Trace.Listeners.Count, Is.EqualTo(initialCount));
    }

    [Test]
    public void StandardOutputLogSource_TeesStreams_StripsAnsi_BuffersPartialLines_AndRestores()
    {
        var originalOut = Console.Out;
        var originalErr = Console.Error;
        using var capturedOut = new StringWriter();
        using var capturedErr = new StringWriter();
        Console.SetOut(capturedOut);
        Console.SetError(capturedErr);
        var wrappedOut = Console.Out;
        var wrappedErr = Console.Error;

        try
        {
            using var settings = CreateInMemorySettings();
            using var collector = new ConsoleLogCollectorService(
                settings,
                new ConsoleOptions
                {
                    CaptureAvaloniaLogger = false,
                    CaptureSystemTrace = false,
                    CaptureStandardOutput = false,
                    CaptureUnobservedTaskExceptions = false,
                });

            using var stdOutSource = new StandardOutputLogSource();
            stdOutSource.Start(collector);

            Console.Write("part1-");
            Console.WriteLine("\x1B[31mpart2\x1B[0m");
            Console.Error.WriteLine("err-line");
            Console.Write("trailing-without-newline");

            stdOutSource.Stop();

            Assert.That(Console.Out, Is.SameAs(wrappedOut));
            Assert.That(Console.Error, Is.SameAs(wrappedErr));
            Assert.That(capturedOut.ToString(), Does.Contain("part1-"));
            Assert.That(capturedErr.ToString(), Does.Contain("err-line"));

            var records = new List<DevToolsLogRecord>();
            collector.CopySnapshot(records, out _);
            Assert.That(records.Any(r => r.Category == "stdout" && r.Message == "part1-part2" && r.Level == DevToolsLogLevel.Information), Is.True);
            Assert.That(records.Any(r => r.Category == "stderr" && r.Message == "err-line" && r.Level == DevToolsLogLevel.Error), Is.True);
            Assert.That(records.Any(r => r.Category == "stdout" && r.Message == "trailing-without-newline"), Is.True);
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalErr);
        }
    }

    [Test]
    public void UnobservedTaskExceptionLogSource_LogsPassivelyWithoutCallingSetObserved()
    {
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        using var source = new UnobservedTaskExceptionLogSource();
        source.Start(collector);

        var inner = new InvalidOperationException("background-crash");
        var eventArgs = new UnobservedTaskExceptionEventArgs(new AggregateException(inner));
        source.OnUnobservedTaskException(null, eventArgs);

        Assert.That(eventArgs.Observed, Is.False);
        var records = new List<DevToolsLogRecord>();
        collector.CopySnapshot(records, out _);
        Assert.That(records, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(records[0].Source, Is.EqualTo("TaskScheduler"));
            Assert.That(records[0].Category, Is.EqualTo("UnobservedTaskException"));
            Assert.That(records[0].Level, Is.EqualTo(DevToolsLogLevel.Error));
            Assert.That(records[0].Message, Is.EqualTo("background-crash"));
        });
    }

    [Test]
    public void QueryParser_AndExporter_HandleStructuredTokensAndFormats()
    {
        var r1 = new DevToolsLogRecord
        {
            SequenceId = 1,
            Level = DevToolsLogLevel.Warning,
            Source = "Avalonia",
            Category = "Binding",
            Message = "Could not bind property Title",
            Properties = [new KeyValuePair<string, object?>("status", 404), new KeyValuePair<string, object?>("path", "/home")],
        };
        var r2 = new DevToolsLogRecord
        {
            SequenceId = 2,
            Level = DevToolsLogLevel.Error,
            Source = "App",
            Category = "Network",
            Message = "Request failed timeout",
            Exception = new TimeoutException("timed out"),
            Properties = [new KeyValuePair<string, object?>("status", 504)],
        };

        var q1 = ConsoleLogQueryParser.Parse("source:Avalonia cat:Binding prop:status=404 -timeout", false, false, false);
        Assert.That(q1.Matches(r1), Is.True);
        Assert.That(q1.Matches(r2), Is.False);

        var q2 = ConsoleLogQueryParser.Parse("level:>=err has:exception", false, false, false);
        Assert.That(q2.Matches(r1), Is.False);
        Assert.That(q2.Matches(r2), Is.True);

        var md = ConsoleLogExporter.ExportFilteredAsMarkdown([r1, r2], "Test scope");
        Assert.That(md, Does.Contain("# Avalonia Console Logs"));
        Assert.That(md, Does.Contain("Could not bind property Title"));
        Assert.That(md, Does.Contain("TimeoutException"));

        var text = ConsoleLogExporter.ExportSingleAsText(r2);
        Assert.That(text, Does.Contain("Request failed timeout"));
        Assert.That(text, Does.Contain("status = 504"));

        var json = ConsoleLogExporter.ExportSingleAsJson(r2);
        using var parsed = JsonDocument.Parse(json);
        Assert.That(parsed.RootElement.GetProperty("level").GetString(), Is.EqualTo("Error"));
        Assert.That(parsed.RootElement.GetProperty("properties").GetProperty("status").GetInt32(), Is.EqualTo(504));
        Assert.That(parsed.RootElement.GetProperty("exception").GetProperty("message").GetString(), Is.EqualTo("timed out"));
    }

    [Test]
    public void LineBufferedSplitter_NormalizesCrLf_SplitCrLf_StandaloneCr_MaxLength_AndFlush()
    {
        var splitter = new LineBufferedSplitter(maxLineLength: 5);

        Assert.That(splitter.Append("ab\r\ncd\r".AsSpan()), Is.EqualTo(new[] { "ab", "cd" }));
        // Leading '\n' after trailing '\r' must be swallowed cleanly.
        Assert.That(splitter.Append("\nef\rgh".AsSpan()), Is.EqualTo(new[] { "ef" }));
        // Overflow splits at maxLineLength (5).
        Assert.That(splitter.Append("123456".AsSpan()), Is.EqualTo(new[] { "gh123", "456" }[..1]));
        Assert.That(splitter.AppendChar('\r'), Is.EqualTo("456"));
        Assert.That(splitter.AppendChar('\n'), Is.Null);
        Assert.That(splitter.AppendChar('x'), Is.Null);
        Assert.That(splitter.FlushPending(), Is.EqualTo("x"));
        Assert.That(splitter.FlushPending(), Is.Null);
    }

    [Test]
    public void ConsoleLogExporter_MarkdownUsesLastTimestampForCoalescedRecords()
    {
        var first = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var last = new DateTimeOffset(2026, 12, 21, 10, 5, 30, TimeSpan.Zero);
        var record = new DevToolsLogRecord
        {
            SequenceId = 1,
            Timestamp = first,
            LastTimestamp = last,
            RepeatCount = 4,
            Level = DevToolsLogLevel.Warning,
            Source = "App",
            Message = "repeated",
        };

        var md = ConsoleLogExporter.ExportFilteredAsMarkdown([record]);
        Assert.That(md, Does.Contain(last.ToLocalTime().ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Test]
    public void Collector_FreezesMutablePropertySnapshots_AndDoesNotFalselyCoalesceAfterMutation()
    {
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        var state = new MutableState("Pending");
        var props = new[] { new KeyValuePair<string, object?>("order", state) };

        collector.Log(DevToolsLogLevel.Information, "Order updated", properties: props);
        state.Status = "Paid";
        collector.Log(DevToolsLogLevel.Information, "Order updated", properties: props);
        state.Status = "Shipped";
        collector.Log(DevToolsLogLevel.Information, "Order updated", properties: props);
        collector.Log(DevToolsLogLevel.Information, "Order updated", properties: props);

        var records = new List<DevToolsLogRecord>();
        collector.CopySnapshot(records, out _);

        Assert.That(records, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            Assert.That(records[0].Properties?[0].Value, Is.EqualTo("State:Pending"));
            Assert.That(records[0].RepeatCount, Is.EqualTo(1));
            Assert.That(records[1].Properties?[0].Value, Is.EqualTo("State:Paid"));
            Assert.That(records[1].RepeatCount, Is.EqualTo(1));
            Assert.That(records[2].Properties?[0].Value, Is.EqualTo("State:Shipped"));
            Assert.That(records[2].RepeatCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void Collector_CoalescesAvaloniaStructsAndNaN_AndDistinguishesUriFragments()
    {
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        collector.Log(
            DevToolsLogLevel.Information,
            "Layout",
            properties:
            [
                new KeyValuePair<string, object?>("bounds", new Rect(1, 2, 30, 40)),
                new KeyValuePair<string, object?>("size", new Size(30, 40)),
                new KeyValuePair<string, object?>("color", Colors.CornflowerBlue),
                new KeyValuePair<string, object?>("offset", double.NaN),
            ]);
        collector.Log(
            DevToolsLogLevel.Information,
            "Layout",
            properties:
            [
                new KeyValuePair<string, object?>("bounds", new Rect(1, 2, 30, 40)),
                new KeyValuePair<string, object?>("size", new Size(30, 40)),
                new KeyValuePair<string, object?>("color", Colors.CornflowerBlue),
                new KeyValuePair<string, object?>("offset", double.NaN),
            ]);

        var uriOne = new Uri("https://example.com/a#one");
        var uriTwo = new Uri("https://example.com/a#two");
        collector.Log(DevToolsLogLevel.Information, "Navigate", properties: [new KeyValuePair<string, object?>("url", uriOne)]);
        collector.Log(DevToolsLogLevel.Information, "Navigate", properties: [new KeyValuePair<string, object?>("url", uriTwo)]);
        collector.Log(
            DevToolsLogLevel.Information,
            "Navigate",
            properties: [new KeyValuePair<string, object?>("url", new Uri("https://example.com/a#two"))]);

        var records = new List<DevToolsLogRecord>();
        collector.CopySnapshot(records, out _);

        Assert.That(records, Has.Count.EqualTo(3));
        Assert.Multiple(() =>
        {
            Assert.That(records[0].RepeatCount, Is.EqualTo(2));
            Assert.That(records[0].Properties?[0].Value, Is.TypeOf<Rect>());
            Assert.That(records[0].Properties?[1].Value, Is.TypeOf<Size>());
            Assert.That(records[0].Properties?[2].Value, Is.TypeOf<Color>());
            Assert.That(records[0].Properties?[3].Value, Is.EqualTo(double.NaN));

            Assert.That(records[1].RepeatCount, Is.EqualTo(1));
            Assert.That(records[1].Properties?[0].Value, Is.TypeOf<Uri>());
            Assert.That(records[2].RepeatCount, Is.EqualTo(2));
            Assert.That(records[2].Properties?[0].Value, Is.TypeOf<Uri>());
        });
    }

    [Test]
    public void Collector_TruncatesOversizedPropertiesAndCounts_AndIsolatesCallerArray()
    {
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        var longString = new string('x', 5000);
        var longObject = new CountingToStringObject(new string('y', 5000));
        var surrogateBoundary = new string('a', AvaloniaLogMessageFormatter.MaxPropertyValueLength - 1) + "😀tail";

        KeyValuePair<string, object?>[] callerArray =
        [
            new("text", longString),
            new("obj", longObject),
            new("emoji", surrogateBoundary),
            new("mutable", "original"),
        ];

        collector.Log(DevToolsLogLevel.Information, "Big", properties: callerArray);
        callerArray[3] = new KeyValuePair<string, object?>("mutable", "tampered");

        var manyProps = new KeyValuePair<string, object?>[AvaloniaLogMessageFormatter.MaxPropertyCount + 10];
        for (var i = 0; i < manyProps.Length; i++)
        {
            manyProps[i] = new KeyValuePair<string, object?>($"k{i}", i);
        }

        collector.Log(DevToolsLogLevel.Information, "Many", properties: manyProps);

        var records = new List<DevToolsLogRecord>();
        collector.CopySnapshot(records, out _);

        Assert.That(records, Has.Count.EqualTo(2));
        var truncatedText = records[0].Properties?[0].Value as string ?? string.Empty;
        var truncatedObj = records[0].Properties?[1].Value as string ?? string.Empty;
        var truncatedEmoji = records[0].Properties?[2].Value as string ?? string.Empty;
        var ellipsisIndex = truncatedEmoji.IndexOf('…');

        Assert.Multiple(() =>
        {
            Assert.That(truncatedText, Does.EndWith("… (truncated, 5000 chars)"));
            Assert.That(truncatedText.Split("… (truncated").Length, Is.EqualTo(2));
            Assert.That(truncatedObj, Does.EndWith("… (truncated, 5000 chars)"));
            Assert.That(truncatedObj.Split("… (truncated").Length, Is.EqualTo(2));
            Assert.That(ellipsisIndex, Is.EqualTo(AvaloniaLogMessageFormatter.MaxPropertyValueLength - 1));
            Assert.That(char.IsHighSurrogate(truncatedEmoji[ellipsisIndex - 1]), Is.False);
            Assert.That(records[0].Properties?[3].Value, Is.EqualTo("original"));

            Assert.That(records[1].Properties, Has.Count.EqualTo(AvaloniaLogMessageFormatter.MaxPropertyCount + 1));
            var marker = records[1].Properties?[AvaloniaLogMessageFormatter.MaxPropertyCount];
            Assert.That(marker?.Key, Is.EqualTo(AvaloniaLogMessageFormatter.TruncatedPropertiesKey));
            Assert.That(marker?.Value, Is.EqualTo(10));
        });
    }

    [Test]
    public void Collector_PausedWrite_SkipsPropertyFormatting()
    {
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });
        collector.IsPaused = true;

        var probe = new CountingToStringObject("value");
        collector.Log(DevToolsLogLevel.Information, "Ignored", properties: [new KeyValuePair<string, object?>("probe", probe)]);

        var count = collector.Count;
        Assert.Multiple(() =>
        {
            Assert.That(probe.ToStringCallCount, Is.EqualTo(0));
            Assert.That(count, Is.EqualTo(0));
        });
    }

    [Test]
    public void AvaloniaLoggerLogSource_FormatsNonScalarTemplateArgumentOnlyOnce_AndSkipsWhenPaused()
    {
        using var settings = CreateInMemorySettings();
        using var collector = new ConsoleLogCollectorService(
            settings,
            new ConsoleOptions
            {
                CaptureAvaloniaLogger = false,
                CaptureSystemTrace = false,
                CaptureStandardOutput = false,
                CaptureUnobservedTaskExceptions = false,
            });

        var previousSink = Logger.Sink;
        using var source = new AvaloniaLoggerLogSource(DevToolsLogLevel.Verbose);
        try
        {
            Logger.Sink = null;
            source.Start(collector);
            var enabledWhileActive = Logger.Sink?.IsEnabled(LogEventLevel.Information, "TestArea");
            var activeProbe = new CountingToStringObject("rendered-once");
            Logger.Sink?.Log(LogEventLevel.Information, "TestArea", null, "Target={Target}", activeProbe);

            collector.IsPaused = true;
            var enabledWhilePaused = Logger.Sink?.IsEnabled(LogEventLevel.Information, "TestArea");
            var pausedProbe = new CountingToStringObject("should-not-format");
            Logger.Sink?.Log(LogEventLevel.Information, "TestArea", null, "Target={Target}", pausedProbe);

            var records = new List<DevToolsLogRecord>();
            collector.CopySnapshot(records, out _);

            Assert.That(records, Has.Count.EqualTo(1));
            Assert.Multiple(() =>
            {
                Assert.That(enabledWhileActive, Is.True);
                Assert.That(enabledWhilePaused, Is.False);
                Assert.That(activeProbe.ToStringCallCount, Is.EqualTo(1));
                Assert.That(pausedProbe.ToStringCallCount, Is.EqualTo(0));
                Assert.That(records[0].Properties?[0].Key, Is.EqualTo("Target"));
                Assert.That(records[0].Properties?[0].Value, Is.EqualTo("rendered-once"));
            });
        }
        finally
        {
            source.Stop();
            Logger.Sink = previousSink;
        }
    }

    [Test]
    public void ConsoleCaptureFilter_ShortCircuitsAvaloniaIsEnabled_AndSkipsCollectorFormatting()
    {
        var consoleOptions = new ConsoleOptions
        {
            CaptureAvaloniaLogger = false,
            CaptureSystemTrace = false,
            CaptureStandardOutput = false,
            CaptureUnobservedTaskExceptions = false,
            CaptureFilter = "-Avalonia/Visual, -App/Noisy",
        };
        using var settings = new DevToolsSettingsService(
            new DevToolsOptions
            {
                PersistSettings = false,
                Console = consoleOptions,
            });
        using var collector = new ConsoleLogCollectorService(settings, consoleOptions);

        var previousSink = Logger.Sink;
        using var source = new AvaloniaLoggerLogSource(
            DevToolsLogLevel.Verbose,
            OpenDevTools.Avalonia.Common.CaptureFilter.Parse(settings.ConsoleCaptureFilter));
        try
        {
            Logger.Sink = null;
            source.Start(collector);

            var visualEnabledBefore = Logger.Sink?.IsEnabled(LogEventLevel.Verbose, "Visual");
            var bindingEnabledBefore = Logger.Sink?.IsEnabled(LogEventLevel.Verbose, "Binding");

            var noisyProbe = new CountingToStringObject("noisy");
            collector.Log(
                DevToolsLogLevel.Information,
                "filtered-out",
                source: "App",
                category: "Noisy",
                properties: [new KeyValuePair<string, object?>("probe", noisyProbe)]);

            var allowedProbe = new CountingToStringObject("allowed");
            collector.Log(
                DevToolsLogLevel.Information,
                "allowed",
                source: "App",
                category: "Keep",
                properties: [new KeyValuePair<string, object?>("probe", allowedProbe)]);

            settings.ConsoleCaptureFilter = "-Avalonia/Binding";
            source.CaptureFilter = OpenDevTools.Avalonia.Common.CaptureFilter.Parse(settings.ConsoleCaptureFilter);
            var visualEnabledAfter = Logger.Sink?.IsEnabled(LogEventLevel.Verbose, "Visual");
            var bindingEnabledAfter = Logger.Sink?.IsEnabled(LogEventLevel.Verbose, "Binding");

            var records = new List<DevToolsLogRecord>();
            collector.CopySnapshot(records, out _);

            Assert.Multiple(() =>
            {
                Assert.That(visualEnabledBefore, Is.False);
                Assert.That(bindingEnabledBefore, Is.True);
                Assert.That(visualEnabledAfter, Is.True);
                Assert.That(bindingEnabledAfter, Is.False);
                Assert.That(noisyProbe.ToStringCallCount, Is.EqualTo(0));
                Assert.That(allowedProbe.ToStringCallCount, Is.EqualTo(1));
                Assert.That(records, Has.Count.EqualTo(1));
                Assert.That(records[0].Message, Is.EqualTo("allowed"));
            });
        }
        finally
        {
            source.Stop();
            Logger.Sink = previousSink;
        }
    }

    private sealed class MutableState(string status)
    {
        public string Status { get; set; } = status;

        public override string ToString() => $"State:{Status}";
    }

    private sealed class CountingToStringObject(string text)
    {
        public int ToStringCallCount { get; private set; }

        public override string ToString()
        {
            ToStringCallCount++;
            return text;
        }
    }

    private sealed class RecordingLogSink(Action<LogEventLevel, string, string> onLog) : ILogSink
    {
        public bool IsEnabled(LogEventLevel level, string area) => true;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            onLog(level, area, messageTemplate);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            onLog(level, area, messageTemplate);
    }

    private sealed class FakeHostElement : TextBlock;

    private sealed class FakeDevToolsRoot : IDevToolsRoot;
}
