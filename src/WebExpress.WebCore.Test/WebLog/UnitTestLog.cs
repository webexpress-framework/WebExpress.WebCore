using WebExpress.WebCore.WebSetting;
using WebExpress.WebCore.WebLog;

namespace WebExpress.WebCore.Test.WebLog
{
    /// <summary>
    /// Unit tests for the Log class, covering the counters, the in-memory 
    /// recent-entry buffer, the EntryLogged event and the file lifecycle.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestLog
    {
        /// <summary>
        /// The drain timeout of the tests that check a flushed console for completeness. The
        /// writer is shared by the whole process, so a loaded machine or a debugger that pauses
        /// it for longer than the five seconds of a host would leave the output incomplete; a
        /// writer that really hangs still fails these tests, just later. The tests run in the
        /// non-parallel collection, so no other test sees the raised timeout.
        /// </summary>
        private static readonly TimeSpan PatientDrainTimeout = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Creates a unique temporary directory for file-based tests.
        /// </summary>
        /// <returns>The path of the created directory.</returns>
        private static string CreateTempDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "wxlogtest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);

            return dir;
        }

        /// <summary>
        /// Tests that warnings, errors, fatal errors and exceptions update the counters and that
        /// errors aggregate exceptions.
        /// </summary>
        [Fact]
        public void CountersAreTracked()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };

            // act
            log.Warning("w");
            log.Error("e");
            log.FatalError("f");
            log.Exception(new Exception("boom"));

            // validation
            Assert.Equal(1, log.WarningCount);
            Assert.Equal(1, log.ExceptionCount);
            // error + fatal error + exception all count as errors
            Assert.Equal(3, log.ErrorCount);
        }

        /// <summary>
        /// Ensures reflection failures retain their nested cause and original throw site in every output.
        /// </summary>
        [Fact]
        public void ExceptionPreservesNestedCauseInConsoleAndFile()
        {
            // arrange
            var dir = CreateTempDirectory();
            var log = new Log { LogMode = LogMode.Append };
            var originalOutput = Console.Out;
            using var output = new StringWriter();
            var exception = Record.Exception(() => Activator.CreateInstance(typeof(FailingPlugin)));
            try
            {
                Console.SetOut(output);
                log.Begin(dir, "exception.log");

                // act
                log.Exception(exception);
                log.Close();

                // validation
                var messages = new[]
                {
                    output.ToString(),
                    File.ReadAllText(Path.Combine(dir, "exception.log")),
                    string.Join(Environment.NewLine, log.GetRecentEntries().Select(entry => entry.Message))
                };
                foreach (var message in messages)
                {
                    Assert.Contains("System.Reflection.TargetInvocationException", message);
                    Assert.Contains("System.InvalidOperationException", message);
                    Assert.Contains("System.IO.IOException", message);
                    Assert.Contains(FailingPlugin.FailureMessage, message);
                    Assert.Contains(nameof(FailingPlugin) + "..ctor", message);
                }
                Assert.Equal(1, log.ExceptionCount);
                Assert.Equal(1, log.ErrorCount);
            }
            finally
            {
                Console.SetOut(originalOutput);
                log.Close();
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// Ensures parallel failures retain every cause rather than only the first inner exception.
        /// </summary>
        [Fact]
        public void ExceptionPreservesAllAggregateCauses()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };
            var exception = new AggregateException(
                new InvalidOperationException("first failure"),
                new IOException("second failure"));

            // act
            log.Exception(exception);

            // validation
            var message = string.Join(Environment.NewLine, log.GetRecentEntries().Select(entry => entry.Message));
            Assert.Contains("System.InvalidOperationException: first failure", message);
            Assert.Contains("System.IO.IOException: second failure", message);
            Assert.Equal(1, log.ExceptionCount);
            Assert.Equal(1, log.ErrorCount);
        }

        /// <summary>
        /// Reproduces constructor failures wrapped by reflection during plugin activation.
        /// </summary>
        private sealed class FailingPlugin
        {
            /// <summary>
            /// Provides a cause longer than the console width to detect diagnostic truncation.
            /// </summary>
            public static string FailureMessage => new string('x', 500) + " root cause";

            /// <summary>
            /// Fails with nested diagnostic context to reproduce an activation error.
            /// </summary>
            public FailingPlugin()
            {
                throw new InvalidOperationException("Plugin initialization failed.", new IOException(FailureMessage));
            }
        }

        /// <summary>
        /// Tests that clearing resets all counters.
        /// </summary>
        [Fact]
        public void ClearResetsCounters()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };
            log.Error("e");
            log.Warning("w");
            log.Exception(new Exception("boom"));

            // act
            log.Clear();

            // validation
            Assert.Equal(0, log.ErrorCount);
            Assert.Equal(0, log.WarningCount);
            Assert.Equal(0, log.ExceptionCount);
        }

        /// <summary>
        /// Tests that logged messages are retained in the in-memory buffer, even when no log file is
        /// written.
        /// </summary>
        [Fact]
        public void RecentEntriesAreRecorded()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };

            // act
            log.Info("hello recent");
            var recent = log.GetRecentEntries();

            // validation
            var entry = recent.Last();
            Assert.Equal("hello recent", entry.Message);
            Assert.Equal(LogLevel.Info, entry.Level);
        }

        /// <summary>
        /// Tests that the recent buffer never grows beyond the configured capacity and keeps the
        /// newest entries.
        /// </summary>
        [Fact]
        public void RecentEntriesHonorCapacity()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off, RecentCapacity = 2 };

            // act
            for (var i = 0; i < 5; i++)
            {
                log.Info("m" + i);
            }
            var recent = log.GetRecentEntries();

            // validation
            Assert.Equal(2, recent.Count);
            Assert.Equal("m3", recent[0].Message);
            Assert.Equal("m4", recent[1].Message);
        }

        /// <summary>
        /// Tests that an entry names the calling class and member. The class comes from the
        /// caller's source file, not from a stack walk, which was the most expensive part of a
        /// logging call.
        /// </summary>
        [Fact]
        public void OriginNamesCallingClassAndMember()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };

            // act
            log.Info("origin");
            log.Warning("origin");

            // validation
            Assert.All(log.GetRecentEntries(), entry => Assert.Equal($"{nameof(UnitTestLog)}.{nameof(OriginNamesCallingClassAndMember)}", entry.Instance));
        }

        /// <summary>
        /// Tests that the class taken from a generic or partial file name stops at the type
        /// parameters or the part suffix, so the origin column names a class that exists.
        /// </summary>
        [Theory]
        [InlineData(@"C:\src\Repository{TEntity}.cs", "Repository.Load")]
        [InlineData("/src/Repository`1.cs", "Repository.Load")]
        [InlineData("/src/Repository.Query.cs", "Repository.Load")]
        public void OriginStripsGenericAndPartialFileNames(string file, string expected)
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };

            // act
            log.Info("origin", "Load", null, file);

            // validation
            Assert.Equal(expected, log.GetRecentEntries().Last().Instance);
        }

        /// <summary>
        /// Tests that neither an exception nor a fatal error waits for the console. They are
        /// logged where the code goes on - in a request or a shutdown drain - which a slow console
        /// would otherwise hold up; the entry still reaches the console with the next flush.
        /// </summary>
        /// <param name="fatal">True to log a fatal error, false to log an exception.</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ErrorDoesNotWaitForConsole(bool fatal)
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };
            var lines = string.Join(Environment.NewLine, Enumerable.Range(0, 20).Select(x => $"console-line-{x}"));
            var originalOutput = Console.Out;
            using var output = new SlowWriter(TimeSpan.FromMilliseconds(500), "console-line-");
            var stopwatch = new System.Diagnostics.Stopwatch();
            var drainTimeout = Log.ConsoleDrainTimeout;

            try
            {
                Log.ConsoleDrainTimeout = PatientDrainTimeout;
                Console.SetOut(output);

                // act
                stopwatch.Start();

                if (fatal)
                {
                    log.FatalError(lines);
                }
                else
                {
                    log.Exception(new InvalidOperationException(lines));
                }

                stopwatch.Stop();
                Log.FlushConsole();
            }
            finally
            {
                Console.SetOut(originalOutput);
                Log.ConsoleDrainTimeout = drainTimeout;
            }

            // validation
            Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(250), $"logging took {stopwatch.Elapsed}");
            Assert.Contains("console-line-19", output.ToString());
        }

        /// <summary>
        /// A console whose writes of the test's own entries take a while, as a redirected or
        /// captured console does. The console is shared by the whole process, so entries other
        /// tests log meanwhile pass through it as well; they are written at once, or each of their
        /// blocks would hold up the test's entry until the flush gives up.
        /// </summary>
        /// <param name="delay">The time a write of the test's entries takes.</param>
        /// <param name="marker">The text that identifies the test's entries.</param>
        private sealed class SlowWriter(TimeSpan delay, string marker) : StringWriter
        {
            /// <summary>
            /// Writes a block of entries, after the delay if it holds the test's entries.
            /// </summary>
            /// <param name="value">The block.</param>
            public override void Write(string value)
            {
                if (value?.Contains(marker, StringComparison.Ordinal) == true)
                {
                    Thread.Sleep(delay);
                }

                base.Write(value);
            }
        }

        /// <summary>
        /// Tests that an explicit origin without a source file - as the Kestrel adapter passes
        /// it - is kept as given rather than prefixed with a class.
        /// </summary>
        [Fact]
        public void ExplicitOriginWithoutFileIsKept()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };

            // act
            log.Error("explicit", "Kestrel", null, null);

            // validation
            Assert.Equal("Kestrel", log.GetRecentEntries().Last().Instance);
        }

        /// <summary>
        /// Tests that the console output of a closed log is complete. The console is written by a
        /// background writer, so stopping the log has to wait until it caught up.
        /// </summary>
        [Fact]
        public void CloseFlushesConsoleInOrder()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };
            var originalOutput = Console.Out;
            using var output = new StringWriter();
            var drainTimeout = Log.ConsoleDrainTimeout;

            try
            {
                Log.ConsoleDrainTimeout = PatientDrainTimeout;
                Console.SetOut(output);

                // act
                for (var i = 0; i < 500; i++)
                {
                    if (i % 7 == 0)
                    {
                        log.Warning("console-order-" + i);
                    }
                    else
                    {
                        log.Info("console-order-" + i);
                    }
                }

                log.Close();
            }
            finally
            {
                Console.SetOut(originalOutput);
                Log.ConsoleDrainTimeout = drainTimeout;
            }

            // validation
            var text = output.ToString();
            var positions = Enumerable.Range(0, 500).Select(i => text.IndexOf("console-order-" + i + " ", StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(-1, positions);
            Assert.Equal(positions.Order(), positions);
        }

        /// <summary>
        /// Tests that the EntryLogged event is raised for each recorded entry.
        /// </summary>
        [Fact]
        public void EntryLoggedEventIsRaised()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };
            LogEntry received = null;
            log.EntryLogged += (s, e) => received = e;

            // act
            log.Info("event payload");

            // validation
            Assert.NotNull(received);
            Assert.Equal("event payload", received.Message);
        }

        /// <summary>
        /// Tests that closing a logger that was never started does not throw, even though no file
        /// path has been configured.
        /// </summary>
        [Fact]
        public void CloseWithoutBeginDoesNotThrow()
        {
            // arrange
            var log = new Log { LogMode = LogMode.Off };

            // act & validation
            var exception = Record.Exception(log.Close);
            Assert.Null(exception);
        }

        /// <summary>
        /// Tests the full append lifecycle: starting, writing and flushing on close produces a file
        /// that contains the message.
        /// </summary>
        [Fact]
        public void AppendWritesToFile()
        {
            // arrange
            var dir = CreateTempDirectory();
            try
            {
                var log = new Log { LogMode = LogMode.Append };

                // act
                log.Begin(dir, "test.log");
                log.Info("written to disk");
                log.Close();

                // validation
                var file = Path.Combine(dir, "test.log");
                Assert.True(File.Exists(file));
                Assert.Contains("written to disk", File.ReadAllText(file));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// Tests that override mode discards an existing log file when logging starts.
        /// </summary>
        [Fact]
        public void OverrideDiscardsExistingFile()
        {
            // arrange
            var dir = CreateTempDirectory();
            var file = Path.Combine(dir, "test.log");
            File.WriteAllText(file, "PREVIOUS CONTENT");
            try
            {
                var log = new Log { LogMode = LogMode.Override };

                // act
                log.Begin(dir, "test.log");
                log.Info("fresh content");
                log.Close();

                // validation
                var content = File.ReadAllText(file);
                Assert.DoesNotContain("PREVIOUS CONTENT", content);
                Assert.Contains("fresh content", content);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// Tests that a malformed log mode in the settings does not crash startup and falls back to
        /// the existing mode.
        /// </summary>
        [Fact]
        public void BeginWithInvalidModeFallsBack()
        {
            // arrange
            var dir = CreateTempDirectory();
            try
            {
                var log = new Log();
                var settings = new LogSettings
                {
                    Mode = "not-a-mode",
                    Debug = false,
                    Path = dir,
                    Encoding = "utf-8",
                    FileName = "settings.log",
                    TimePattern = "HH:mm:ss"
                };

                // act
                var exception = Record.Exception(() => log.Begin(settings));
                log.Close();

                // validation
                Assert.Null(exception);
                Assert.Equal(LogMode.Append, log.LogMode);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// Tests that a valid log mode in the settings is parsed case-insensitively.
        /// </summary>
        [Fact]
        public void BeginParsesModeCaseInsensitive()
        {
            // arrange
            var dir = CreateTempDirectory();
            try
            {
                var log = new Log();
                var settings = new LogSettings
                {
                    Mode = "override",
                    Debug = false,
                    Path = dir,
                    Encoding = "utf-8",
                    FileName = "settings.log",
                    TimePattern = "HH:mm:ss"
                };

                // act
                log.Begin(settings);
                log.Close();

                // validation
                Assert.Equal(LogMode.Override, log.LogMode);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
