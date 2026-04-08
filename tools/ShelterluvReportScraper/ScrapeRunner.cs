using System.Globalization;
using System.Linq;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Interactions;
using OpenQA.Selenium.Support.UI;

namespace ShelterluvReportScraper;

public sealed class ScrapeRunner : IDisposable
{
    private readonly ScraperConfig _config;
    private readonly DateOnly _dateFrom;
    private readonly DateOnly _dateTo;
    private readonly string _downloadDir;
    /// <summary>Directory containing <c>scraper-config.json</c>; used to resolve relative <c>saveDebug</c> paths.</summary>
    private readonly string _configDirectory;
    private IWebDriver? _driver;
    private readonly Dictionary<string, string> _env;

    public ScrapeRunner(ScraperConfig config, DateOnly dateFrom, DateOnly dateTo, string downloadDir, IReadOnlyDictionary<string, string> env, string configDirectory)
    {
        _config = config;
        _dateFrom = dateFrom;
        _dateTo = dateTo;
        _downloadDir = downloadDir;
        _configDirectory = configDirectory;
        _env = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase);
    }

    public void Run()
    {
        Directory.CreateDirectory(_downloadDir);
        var dir = Path.GetFullPath(_downloadDir);
        var debugDir = Path.Combine(dir, "scraper-debug");
        Directory.CreateDirectory(debugDir);
        Console.WriteLine($"Ensured directory exists: {debugDir}");
        Console.Out.Flush();

        var options = new ChromeOptions();
        if (_config.Headless)
        {
            options.AddArgument("--headless=new");
            options.AddArgument("--disable-gpu");
        }
        options.AddArgument("--window-size=" + _config.WindowWidth + "," + _config.WindowHeight);
        options.AddUserProfilePreference("download.default_directory", dir);
        options.AddUserProfilePreference("download.prompt_for_download", false);
        options.AddUserProfilePreference("download.directory_upgrade", true);
        options.AddUserProfilePreference("safebrowsing.enabled", true);

        Console.WriteLine("Launching Chrome (this can take a while the first time while ChromeDriver downloads a matching driver)…");
        Console.Out.Flush();
        _driver = new ChromeDriver(options);
        Console.WriteLine("Chrome session ready.");
        Console.Out.Flush();

        _driver.Manage().Timeouts().ImplicitWait = TimeSpan.FromSeconds(_config.ImplicitWaitSeconds);

        Console.WriteLine($"Placeholder dates: start={_dateFrom:yyyy-MM-dd} end={_dateTo:yyyy-MM-dd} (verify end matches today for incremental syncs).");
        Console.Out.Flush();

        var markerFile = Path.Combine(dir, ".scraper-download-marker");
        HashSet<string>? snapshot = null;

        var steps = _config.Actions;
        Console.WriteLine($"Running {steps.Count} action(s).");
        Console.Out.Flush();
        for (var stepIndex = 0; stepIndex < steps.Count; stepIndex++)
        {
            var action = steps[stepIndex];
            var type = NormalizeActionType(action.Type);
            Console.WriteLine($"Step {stepIndex + 1}/{steps.Count}: {action.Type ?? "(null)"} → normalized='{type}'");
            Console.Out.Flush();

            switch (type)
            {
                case "goto":
                    if (string.IsNullOrWhiteSpace(action.Url))
                        throw new InvalidOperationException("goto action requires url");
                    _driver.Navigate().GoToUrl(Substitute(action.Url!));
                    break;
                case "fill":
                    {
                        var text = ResolveFillValue(action);
                        FillElementReliable(action.Selector!, text);
                        break;
                    }
                case "selectoption":
                    {
                        if (string.IsNullOrWhiteSpace(action.Selector))
                            throw new InvalidOperationException("selectOption requires selector.");
                        var el = FindElement(action.Selector);
                        var select = new SelectElement(el);
                        var by = (action.SelectBy ?? "text").Trim().ToLowerInvariant();
                        var v = ResolveFillValue(action);
                        switch (by)
                        {
                            case "text":
                                select.SelectByText(v);
                                break;
                            case "value":
                                select.SelectByValue(v);
                                break;
                            case "index":
                                if (!int.TryParse(v.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var idx))
                                    throw new InvalidOperationException($"selectOption selectBy index requires a numeric value, got '{v}'.");
                                select.SelectByIndex(idx);
                                break;
                            default:
                                throw new InvalidOperationException($"selectOption unknown selectBy '{by}' (use text, value, or index).");
                        }
                        break;
                    }
                case "click":
                    {
                        var handlesBefore = Driver.WindowHandles.Count;
                        FindElement(action.Selector).Click();
                        if (action.OpensNewWindow)
                        {
                            var timeoutSec = action.Seconds ?? _config.ImplicitWaitSeconds;
                            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(5, timeoutSec));
                            while (DateTime.UtcNow < deadline && Driver.WindowHandles.Count <= handlesBefore)
                                Thread.Sleep(300);
                            if (Driver.WindowHandles.Count <= handlesBefore)
                                throw new TimeoutException("opensNewWindow: no new window/tab appeared within the timeout.");
                            Driver.SwitchTo().Window(Driver.WindowHandles.Last());
                        }
                        break;
                    }
                case "setchecked":
                    {
                        if (!action.Checked.HasValue)
                            throw new InvalidOperationException("setChecked requires \"checked\": true or false.");
                        var el = FindElement(action.Selector);
                        SetCheckedReliable(el, action.Checked.Value);
                        break;
                    }
                case "setswitch":
                    {
                        if (!action.AriaChecked.HasValue)
                            throw new InvalidOperationException("setSwitch requires \"ariaChecked\": true or false.");
                        if (string.IsNullOrWhiteSpace(action.Selector))
                            throw new InvalidOperationException("setSwitch requires selector.");
                        SetRoleSwitch(action.Selector!, action.AriaChecked.Value, action.Seconds ?? _config.ImplicitWaitSeconds);
                        break;
                    }
                case "switchwindow":
                    {
                        var handles = Driver.WindowHandles.ToList();
                        if (handles.Count == 0)
                            throw new InvalidOperationException("switchWindow: no windows open.");
                        var w = (action.Window ?? "last").Trim().ToLowerInvariant();
                        string pick = w switch
                        {
                            "" or "last" => handles[^1],
                            "first" => handles[0],
                            _ when int.TryParse(w, out var idx) && idx >= 0 && idx < handles.Count => handles[idx],
                            _ => throw new InvalidOperationException($"switchWindow: unknown window '{action.Window}' (use last, first, or a numeric index).")
                        };
                        Driver.SwitchTo().Window(pick);
                        break;
                    }
                case "pause":
                    Thread.Sleep(TimeSpan.FromSeconds(Math.Max(1, action.Seconds ?? 2)));
                    break;
                case "waitvisible":
                    {
                        var sel = action.Selector ?? "";
                        RunWithZeroImplicitWait(() =>
                        {
                            var wait = new WebDriverWait(_driver, TimeSpan.FromSeconds(action.Seconds ?? _config.ImplicitWaitSeconds));
                            try
                            {
                                wait.Until(d => AnyElementDisplayed(d, sel));
                            }
                            catch (WebDriverTimeoutException ex)
                            {
                                throw new TimeoutException(
                                    $"waitVisible timed out after {action.Seconds ?? _config.ImplicitWaitSeconds}s (selector: {sel}). Current URL: {Driver.Url}",
                                    ex);
                            }
                        });
                        break;
                    }
                case "waitclickable":
                    {
                        var sel = action.Selector ?? "";
                        RunWithZeroImplicitWait(() =>
                        {
                            var wait = new WebDriverWait(_driver, TimeSpan.FromSeconds(action.Seconds ?? _config.ImplicitWaitSeconds));
                            try
                            {
                                // Prefer any *visible* match (duplicate templates often put a hidden node first).
                                // Date pickers may be readonly; some stacks report Enabled=false though the field is usable via JS fill.
                                wait.Until(d => AnyElementReadyForInputOrClick(d, sel));
                            }
                            catch (WebDriverTimeoutException ex)
                            {
                                throw new TimeoutException(
                                    $"waitClickable timed out after {action.Seconds ?? _config.ImplicitWaitSeconds}s (selector: {sel}). Current URL: {Driver.Url}. " +
                                    "Tip: ensure the report finished loading (no gray overlay). If inputs stay disabled, extend the pause before this step.",
                                    ex);
                            }
                        });
                        break;
                    }
                case "waiturl":
                    {
                        var contains = string.IsNullOrWhiteSpace(action.UrlContains) ? null : Substitute(action.UrlContains!);
                        var notContains = string.IsNullOrWhiteSpace(action.UrlNotContains) ? null : Substitute(action.UrlNotContains!);
                        if (contains == null && notContains == null)
                            throw new InvalidOperationException("waitUrl requires urlContains and/or urlNotContains.");

                        var timeoutSec = Math.Max(1, action.Seconds ?? _config.ImplicitWaitSeconds);
                        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(timeoutSec);
                        var matched = false;
                        while (DateTime.UtcNow < deadline)
                        {
                            var url = Driver.Url ?? "";
                            if (contains != null && !url.Contains(contains, StringComparison.OrdinalIgnoreCase))
                            {
                                Thread.Sleep(300);
                                continue;
                            }
                            if (notContains != null && url.Contains(notContains, StringComparison.OrdinalIgnoreCase))
                            {
                                Thread.Sleep(300);
                                continue;
                            }
                            matched = true;
                            break;
                        }
                        if (!matched)
                        {
                            throw new TimeoutException(
                                $"waitUrl timed out after {timeoutSec}s. Last URL: {Driver.Url}. " +
                                $"Expected urlContains='{contains ?? "(any)"}' urlNotContains='{notContains ?? "(none)"}'.");
                        }
                        break;
                    }
                case "savedebug":
                    SaveDebugSnapshot(action.Value);
                    break;
                case "cleardownloadsmarker":
                    if (File.Exists(markerFile))
                        File.Delete(markerFile);
                    snapshot = new HashSet<string>(Directory.GetFiles(dir), StringComparer.OrdinalIgnoreCase);
                    File.WriteAllText(markerFile, DateTime.UtcNow.ToString("O"));
                    break;
                case "waitdownload":
                    {
                        var timeout = TimeSpan.FromSeconds(Math.Max(5, action.Seconds ?? 120));
                        var glob = string.IsNullOrWhiteSpace(action.FileGlob) ? "*.xlsx" : action.FileGlob!;
                        var pattern = GlobToRegex(glob);
                        var before = snapshot ?? new HashSet<string>(Directory.GetFiles(dir), StringComparer.OrdinalIgnoreCase);
                        var deadline = DateTime.UtcNow + timeout;
                        string? found = null;
                        while (DateTime.UtcNow < deadline)
                        {
                            foreach (var f in Directory.GetFiles(dir))
                            {
                                if (before.Contains(f)) continue;
                                var name = Path.GetFileName(f);
                                if (name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (!System.Text.RegularExpressions.Regex.IsMatch(name, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                    continue;
                                found = f;
                                break;
                            }
                            if (found != null) break;
                            Thread.Sleep(500);
                        }
                        if (found == null)
                            throw new TimeoutException($"No new file matching '{glob}' in {_downloadDir} within {timeout.TotalSeconds}s");
                        Console.WriteLine($"Downloaded: {found}");
                        if (!string.IsNullOrWhiteSpace(action.RenameTo))
                        {
                            var nameOnly = Substitute(action.RenameTo.Trim());
                            if (nameOnly.Contains("..", StringComparison.Ordinal) ||
                                nameOnly.Contains('/', StringComparison.Ordinal) ||
                                nameOnly.Contains('\\', StringComparison.Ordinal))
                                throw new InvalidOperationException("renameTo must be a single file name, not a path.");
                            foreach (var ch in Path.GetInvalidFileNameChars())
                                nameOnly = nameOnly.Replace(ch, '_');
                            var targetPath = Path.Combine(dir, nameOnly);
                            if (File.Exists(targetPath))
                                File.Delete(targetPath);
                            File.Move(found, targetPath);
                            Console.WriteLine($"Renamed download to: {targetPath}");
                        }
                        snapshot = new HashSet<string>(Directory.GetFiles(dir), StringComparer.OrdinalIgnoreCase);
                        break;
                    }
                default:
                    throw new NotSupportedException($"Unknown action type: '{action.Type}' (step {stepIndex + 1})");
            }

            if (_config.ActionDelayMs > 0)
                Thread.Sleep(_config.ActionDelayMs);
        }

        Console.WriteLine("All actions completed.");
        Console.Out.Flush();
    }

    private static string NormalizeActionType(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return "";
        var span = raw.AsSpan().Trim();
        Span<char> buf = stackalloc char[span.Length];
        var n = 0;
        foreach (var c in span)
        {
            if (!char.IsWhiteSpace(c) && c < 0xFE00) // drop BOM / ZWSP etc. in the middle
                buf[n++] = c;
        }
        return new string(buf[..n]).ToLowerInvariant();
    }

    private IWebDriver Driver => _driver ?? throw new InvalidOperationException("Driver not started");

    /// <summary>
    /// Writes <c>PageSource</c>, a PNG screenshot, and a small metadata file for offline inspection (commit the folder or attach in chat).
    /// <paramref name="value"/> is an optional directory (relative to the config JSON folder unless rooted); default <c>scraper-debug</c> under <c>downloadDirectory</c>.
    /// </summary>
    private void SaveDebugSnapshot(string? value)
    {
        var folder = ResolveDebugOutputDirectory(value);
        Console.WriteLine($"saveDebug: writing to {folder}");
        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture);
        var prefix = Path.Combine(folder, stamp);

        File.WriteAllText(prefix + "_page.html", Driver.PageSource);

        var meta = new System.Text.StringBuilder();
        meta.AppendLine("url=" + Driver.Url);
        meta.AppendLine("title=" + Driver.Title);
        meta.AppendLine("windowHandles=" + Driver.WindowHandles.Count);
        meta.AppendLine("utc=" + DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        File.WriteAllText(prefix + "_meta.txt", meta.ToString());

        if (Driver is ITakesScreenshot takes)
        {
            var bytes = takes.GetScreenshot().AsByteArray;
            File.WriteAllBytes(prefix + "_page.png", bytes);
        }

        Console.WriteLine($"saveDebug: finished {prefix}_page.html, _meta.txt, _page.png");
    }

    private string ResolveDebugOutputDirectory(string? value)
    {
        var raw = string.IsNullOrWhiteSpace(value)
            ? Path.Combine(_downloadDir, "scraper-debug")
            : Substitute(value.Trim());
        if (Path.IsPathRooted(raw))
            return Path.GetFullPath(raw);
        return Path.GetFullPath(Path.Combine(_configDirectory, raw));
    }

    /// <summary>
    /// Shelterluv uses Alpine <c>role="switch"</c> with <c>window.addEventListener('toggle-enabled', …)</c>; plain Selenium clicks often do not run <c>@click</c>.
    /// We fire that custom event (matching <c>$el.id</c>), then synthetic pointer/mouse events, then <see cref="Actions"/> click.
    /// </summary>
    private void SetRoleSwitch(string selector, bool wantAriaChecked, int timeoutSeconds)
    {
        var js = (IJavaScriptExecutor)Driver;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds));
        var wave = 0;
        while (DateTime.UtcNow < deadline && wave++ < 20)
        {
            var el = FindElement(selector);
            js.ExecuteScript("arguments[0].scrollIntoView({block:'center'});", el);
            Thread.Sleep(120);

            if (ReadSwitchOn(el) == wantAriaChecked)
                return;

            if (IsTruthyDomString(el.GetDomProperty("disabled")))
                throw new InvalidOperationException("setSwitch: control is disabled; wait for the report to finish loading.");

            js.ExecuteScript(
                """
                var el = arguments[0];
                if (window.Alpine && typeof Alpine.$data === 'function') {
                  try {
                    var d = Alpine.$data(el);
                    if (d && typeof d.toggleIfNotDisabled === 'function')
                      d.toggleIfNotDisabled();
                  } catch (e) {}
                }
                """,
                el);
            Thread.Sleep(450);
            el = FindElement(selector);
            if (ReadSwitchOn(el) == wantAriaChecked)
                return;

            var id = el.GetDomAttribute("id");
            if (!string.IsNullOrEmpty(id))
            {
                js.ExecuteScript(
                    """
                    window.dispatchEvent(new CustomEvent('toggle-enabled', {
                      bubbles: true,
                      detail: { id: arguments[0] }
                    }));
                    """,
                    id);
                Thread.Sleep(500);
                el = FindElement(selector);
                if (ReadSwitchOn(el) == wantAriaChecked)
                    return;
            }

            js.ExecuteScript(
                """
                var el = arguments[0];
                try {
                  if (typeof PointerEvent !== 'undefined') {
                    el.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, cancelable: true, view: window, pointerId: 1, button: 0, clientX: 1, clientY: 1 }));
                    el.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, cancelable: true, view: window, pointerId: 1, button: 0, clientX: 1, clientY: 1 }));
                  }
                } catch (e) {}
                el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, cancelable: true, view: window, button: 0, clientX: 1, clientY: 1 }));
                el.dispatchEvent(new MouseEvent('mouseup', { bubbles: true, cancelable: true, view: window, button: 0, clientX: 1, clientY: 1 }));
                el.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window, button: 0, clientX: 1, clientY: 1 }));
                el.click();
                """,
                el);
            Thread.Sleep(500);
            el = FindElement(selector);
            if (ReadSwitchOn(el) == wantAriaChecked)
                return;

            el = FindElement(selector);
            try
            {
                new Actions(Driver).MoveToElement(el).Pause(TimeSpan.FromMilliseconds(80)).Click().Perform();
            }
            catch
            {
                el.Click();
            }
            Thread.Sleep(500);
        }

        var final = FindElement(selector);
        if (ReadSwitchOn(final) != wantAriaChecked)
        {
            throw new InvalidOperationException(
                $"setSwitch: could not reach aria-checked={wantAriaChecked} within {timeoutSeconds}s " +
                $"(read as on={ReadSwitchOn(final)}, aria-checked attr='{final.GetDomAttribute("aria-checked")}').");
        }
    }

    private static bool IsTruthyDomString(string? s) =>
        string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads switch &quot;on&quot; from aria, reflected property, then Tailwind classes on Shelterluv&apos;s pill.</summary>
    private static bool ReadSwitchOn(IWebElement el)
    {
        var attr = el.GetDomAttribute("aria-checked");
        if (!string.IsNullOrWhiteSpace(attr))
            return ParseAriaChecked(attr);
        var prop = el.GetDomProperty("ariaChecked");
        if (!string.IsNullOrWhiteSpace(prop))
            return ParseAriaChecked(prop);
        var cls = el.GetDomAttribute("class") ?? "";
        if (cls.Contains("bg-gray-100", StringComparison.Ordinal) && !cls.Contains("bg-green-600", StringComparison.Ordinal))
            return false;
        if (cls.Contains("bg-green-600", StringComparison.Ordinal))
            return true;
        return false;
    }

    private static bool ParseAriaChecked(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;
        if (value.Equals("true", StringComparison.OrdinalIgnoreCase))
            return true;
        if (value.Equals("false", StringComparison.OrdinalIgnoreCase))
            return false;
        return value.Trim() == "1";
    }

    /// <summary>
    /// SPA checkboxes often hide the native input or use React state. Scroll, click associated label, then set DOM + events, then verify.
    /// </summary>
    private void SetCheckedReliable(IWebElement input, bool want)
    {
        var js = (IJavaScriptExecutor)Driver;
        js.ExecuteScript("arguments[0].scrollIntoView({block:'center'});", input);
        Thread.Sleep(200);

        if (input.Selected == want)
            return;

        js.ExecuteScript(
            """
            var input = arguments[0];
            var want = arguments[1];
            if (input.checked === want) return;
            var label = input.closest ? input.closest('label') : null;
            if (label) { label.click(); return; }
            var id = input.getAttribute('id');
            if (id && window.CSS && CSS.escape) {
              var lab = document.querySelector('label[for="' + CSS.escape(id) + '"]');
              if (lab) { lab.click(); return; }
            }
            var row = input.closest ? input.closest('div, tr, li, fieldset, section') : null;
            if (row) {
              var t = row.innerText || '';
              if (/show\s+available\s+animals\s+only/i.test(t)) { input.click(); return; }
            }
            input.click();
            """,
            input,
            want);
        Thread.Sleep(400);

        if (input.Selected == want)
            return;

        js.ExecuteScript(
            """
            var input = arguments[0];
            var want = arguments[1];
            if (input.checked !== want) {
              input.checked = want;
              input.dispatchEvent(new Event('input', { bubbles: true }));
              input.dispatchEvent(new Event('change', { bubbles: true }));
            }
            """,
            input,
            want);
        Thread.Sleep(300);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && input.Selected != want)
            Thread.Sleep(150);

        if (input.Selected != want)
        {
            throw new InvalidOperationException(
                $"setChecked: could not set checkbox to {want} (DOM still shows checked={input.Selected}). " +
                "The control may not be a native input[type=checkbox]; inspect the page and update the selector.");
        }
    }

    /// <summary>Scrolls into view, waits until displayed+enabled, then <c>Clear</c>+<c>SendKeys</c> or JS value fallback for Shelterluv/Alpine inputs.</summary>
    private void FillElementReliable(string selector, string text)
    {
        var js = (IJavaScriptExecutor)Driver;
        var interactDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(40);
        while (DateTime.UtcNow < interactDeadline)
        {
            try
            {
                var el = FindBestInteractableElement(Driver, selector);
                if (el == null)
                {
                    Thread.Sleep(250);
                    continue;
                }

                js.ExecuteScript("arguments[0].scrollIntoView({block:'center', inline:'nearest'});", el);
                Thread.Sleep(Math.Max(120, _config.ActionDelayMs));
                if (!(el.Displayed && IsReadyForInteraction(el)))
                {
                    Thread.Sleep(250);
                    continue;
                }

                try
                {
                    el.Clear();
                    el.SendKeys(text ?? "");
                    return;
                }
                catch (InvalidElementStateException)
                {
                    // Also covers ElementNotInteractableException (subclass in Selenium 4.x).
                    var target = FindBestInteractableElement(Driver, selector) ?? FindElement(selector);
                    JsSetInputValue(js, target, text);
                    return;
                }
            }
            catch (StaleElementReferenceException)
            {
                Thread.Sleep(150);
            }
        }

        {
            var target = FindBestInteractableElement(Driver, selector) ?? FindElement(selector);
            JsSetInputValue(js, target, text);
        }

        static void JsSetInputValue(IJavaScriptExecutor jsExecutor, IWebElement inputEl, string? v)
        {
            jsExecutor.ExecuteScript(
                """
                var el = arguments[0], val = arguments[1] || '';
                el.focus();
                el.value = val;
                el.dispatchEvent(new Event('input', { bubbles: true }));
                el.dispatchEvent(new Event('change', { bubbles: true }));
                try { el.dispatchEvent(new Event('blur', { bubbles: true })); } catch (e) {}
                """,
                inputEl,
                v ?? "");
        }
    }

    private IWebElement FindElement(string? selector) => FindElement(Driver, selector!);

    /// <summary>Explicit waits must use zero implicit wait or each poll can block for the full implicit timeout.</summary>
    private void RunWithZeroImplicitWait(Action action)
    {
        var t = Driver.Manage().Timeouts().ImplicitWait;
        Driver.Manage().Timeouts().ImplicitWait = TimeSpan.Zero;
        try
        {
            action();
        }
        finally
        {
            Driver.Manage().Timeouts().ImplicitWait = t;
        }
    }

    private static IReadOnlyList<IWebElement> FindElements(IWebDriver driver, string selector)
    {
        if (string.IsNullOrWhiteSpace(selector))
            throw new InvalidOperationException("selector is required");
        if (selector.TrimStart().StartsWith("//", StringComparison.Ordinal))
            return driver.FindElements(By.XPath(selector));
        return driver.FindElements(By.CssSelector(selector));
    }

    private static bool AnyElementDisplayed(IWebDriver d, string sel)
    {
        foreach (var e in FindElements(d, sel))
        {
            try
            {
                if (e.Displayed)
                    return true;
            }
            catch (StaleElementReferenceException)
            {
                /* next */
            }
        }

        return false;
    }

    private static bool AnyElementReadyForInputOrClick(IWebDriver d, string sel)
    {
        foreach (var e in FindElements(d, sel))
        {
            try
            {
                if (IsReadyForInteraction(e))
                    return true;
            }
            catch (StaleElementReferenceException)
            {
                /* next */
            }
        }

        return false;
    }

    /// <summary>First displayed, non-disabled field that is enabled or readonly (date widgets).</summary>
    private static IWebElement? FindBestInteractableElement(IWebDriver driver, string selector)
    {
        foreach (var e in FindElements(driver, selector))
        {
            try
            {
                if (IsReadyForInteraction(e))
                    return e;
            }
            catch (StaleElementReferenceException)
            {
                /* next */
            }
        }

        return null;
    }

    private static bool IsDomDisabled(IWebElement e)
    {
        try
        {
            if (e.GetDomAttribute("disabled") != null)
                return true;
            if (IsTruthyDomString(e.GetDomProperty("disabled")))
                return true;
        }
        catch
        {
            /* ignore */
        }

        return false;
    }

    private static bool IsReadOnlyInput(IWebElement e)
    {
        try
        {
            if (e.GetDomAttribute("readonly") != null || e.GetDomAttribute("readOnly") != null)
                return true;
            if (IsTruthyDomString(e.GetDomProperty("readOnly")))
                return true;
        }
        catch
        {
            /* ignore */
        }

        return false;
    }

    private static bool IsReadyForInteraction(IWebElement e)
    {
        if (!e.Displayed || IsDomDisabled(e))
            return false;
        if (IsReadOnlyInput(e))
            return true;
        return e.Enabled;
    }

    private static IWebElement FindElement(IWebDriver driver, string selector)
    {
        if (string.IsNullOrWhiteSpace(selector))
            throw new InvalidOperationException("selector is required");
        if (selector.TrimStart().StartsWith("//", StringComparison.Ordinal))
            return driver.FindElement(By.XPath(selector));
        return driver.FindElement(By.CssSelector(selector));
    }

    private string ResolveFillValue(ScrapeAction action)
    {
        string raw;
        if (!string.IsNullOrWhiteSpace(action.EnvKey))
        {
            var k = action.EnvKey!.Trim();
            if (!_env.TryGetValue(k, out var v) || string.IsNullOrEmpty(v))
                v = Environment.GetEnvironmentVariable(k) ?? "";
            if (string.IsNullOrEmpty(v))
                throw new InvalidOperationException($"Environment variable '{k}' is not set (use .env or system env)");
            raw = v;
        }
        else
            raw = action.Value ?? "";

        return Substitute(raw);
    }

    private string Substitute(string s)
    {
        var tz = string.IsNullOrWhiteSpace(_config.TimeZoneOffset) ? "-06:00" : _config.TimeZoneOffset.Trim();
        var fromIso = $"{_dateFrom:yyyy-MM-dd}T00:00:00{tz}";
        var toIso = $"{_dateTo:yyyy-MM-dd}T23:59:59{tz}";

        // Longest tokens first so e.g. {dateFrom} does not mangle {dateFromIso} or {dateFromUs}.
        var fromUs = _dateFrom.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
        var toUs = _dateTo.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
        var r = s.Replace("{dateFromEncoded}", Uri.EscapeDataString(fromIso), StringComparison.Ordinal)
            .Replace("{dateToEncoded}", Uri.EscapeDataString(toIso), StringComparison.Ordinal)
            .Replace("{dateFromIso}", fromIso, StringComparison.Ordinal)
            .Replace("{dateToIso}", toIso, StringComparison.Ordinal)
            .Replace("{dateFromUs}", fromUs, StringComparison.Ordinal)
            .Replace("{dateToUs}", toUs, StringComparison.Ordinal)
            .Replace("{dateFrom}", _dateFrom.ToString("yyyy-MM-dd"), StringComparison.Ordinal)
            .Replace("{dateTo}", _dateTo.ToString("yyyy-MM-dd"), StringComparison.Ordinal);

        var start = 0;
        while (true)
        {
            var i = r.IndexOf("{env:", start, StringComparison.Ordinal);
            if (i < 0) break;
            var j = r.IndexOf('}', i + 4);
            if (j < 0) break;
            var key = r.Substring(i + 5, j - i - 5).Trim();
            var val = _env.TryGetValue(key, out var v) ? v : Environment.GetEnvironmentVariable(key) ?? "";
            r = r.Remove(i, j - i + 1).Insert(i, val);
            start = i + val.Length;
        }

        return r;
    }

    private static string GlobToRegex(string glob)
    {
        var escaped = System.Text.RegularExpressions.Regex.Escape(glob).Replace("\\*", ".*", StringComparison.Ordinal);
        return "^" + escaped + "$";
    }

    public void Dispose()
    {
        try { _driver?.Quit(); } catch { /* ignore */ }
        _driver = null;
    }
}
