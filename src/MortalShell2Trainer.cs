using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

namespace TimeSaverTrainer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool created;
            using (Mutex instance = new Mutex(false, "Local\\MortalShell2_TimeSaver_Day1", out created))
            {
                if (!created)
                {
                    MessageBox.Show("The Mortal Shell II Time Saver is already running.", "Time Saver", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrainerForm());
            }
        }
    }

    internal sealed class TrainerForm : Form
    {
        private const string ProcessName = "MortalShell2-Win64-Shipping";
        private const string SupportedSha256 = "BDEDDB33D61E876E94B6C30C8EA198AECFDEFFB557D6F5678C92D1C4C17AAE69";
        private static readonly string[] BlockedModuleFragments =
        {
            "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEService_x64",
            "vgc", "vgtray", "FACEIT", "ESEA"
        };

        private readonly Label state = new Label();
        private readonly Label build = new Label();
        private readonly Label safety = new Label();
        private readonly Label status = new Label();
        private readonly Label speedValue = new Label();
        private readonly Label tarstoneSummary = new Label();
        private readonly TabControl tabs = new TabControl();
        private readonly TrackBar speed = new TrackBar();
        private readonly CheckBox godMode = new CheckBox();
        private readonly CheckBox infiniteAbilities = new CheckBox();
        private readonly CheckBox infiniteHeals = new CheckBox();
        private readonly CheckBox goldEnabled = new CheckBox();
        private readonly CheckBox gloomEnabled = new CheckBox();
        private readonly CheckBox criticalEnabled = new CheckBox();
        private readonly NumericUpDown goldMultiplier = NewNumber(10, 100, 10);
        private readonly NumericUpDown gloomMultiplier = NewNumber(10, 100, 10);
        private readonly NumericUpDown criticalChance = NewNumber(0, 100, 10);
        private readonly NumericUpDown ovaAmount = NewNumber(1, 175, 1);
        private readonly NumericUpDown upgradeDelta = NewNumber(1, 25, 1);
        private readonly NumericUpDown tarstoneLevel = NewNumber(1, 3, 3);
        private readonly NumericUpDown materialAmount = NewNumber(0, 99999999, 100);
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Button refresh = new Button();
        private readonly MovementHook movementHook = new MovementHook();
        private readonly PlayerStatsController playerStats = new PlayerStatsController();
        private readonly InventoryController inventory = new InventoryController();
        private readonly GameFunctionController gameFunctions = new GameFunctionController();
        private readonly TarstoneController tarstones = new TarstoneController();
        private int attachedPid;
        private bool closing;

        public TrainerForm()
        {
            Text = "Mortal Shell II — Offline Time Saver";
            ClientSize = new Size(940, 790);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Color.FromArgb(24, 25, 28);
            ForeColor = Color.Gainsboro;
            Font = new Font("Segoe UI", 10F);

            Label title = NewLabel("MORTAL SHELL II — OFFLINE TIME SAVER", 24, 18, 700, 32, 16F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(220, 184, 105);
            Controls.Add(title);

            state.SetBounds(25, 58, 885, 26);
            state.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            Controls.Add(state);
            build.SetBounds(25, 86, 885, 42);
            Controls.Add(build);
            safety.SetBounds(25, 127, 885, 34);
            safety.ForeColor = Color.Silver;
            Controls.Add(safety);

            tabs.SetBounds(20, 168, 900, 505);
            tabs.Enabled = false;
            Controls.Add(tabs);
            BuildEssentialsTab();
            BuildProgressionTab();
            BuildMaterialsTab();
            BuildMapTab();

            status.SetBounds(25, 684, 760, 70);
            status.ForeColor = Color.Silver;
            status.Text = "Controls unlock after the exact executable and live signatures are verified.";
            Controls.Add(status);

            refresh.Text = "Refresh";
            refresh.SetBounds(805, 706, 105, 34);
            refresh.Click += delegate { RefreshState(); };
            Controls.Add(refresh);

            timer.Interval = 50;
            int refreshTicks = 0;
            timer.Tick += delegate
            {
                try
                {
                    playerStats.Tick(godMode.Checked, godMode.Checked, infiniteAbilities.Checked,
                        infiniteHeals.Checked, infiniteAbilities.Checked, infiniteAbilities.Checked,
                        goldEnabled.Checked, (float)goldMultiplier.Value / 10.0f,
                        gloomEnabled.Checked, (float)gloomMultiplier.Value / 10.0f,
                        criticalEnabled.Checked, (float)criticalChance.Value / 100.0f);
                }
                catch (Exception ex) { SetStatus("Stats update refused: " + ex.Message, false); }
                if (++refreshTicks >= 30) { refreshTicks = 0; RefreshState(); }
            };
            timer.Start();
            RefreshState();
            FormClosed += delegate { closing = true; Detach(); };
        }

        private void BuildEssentialsTab()
        {
            TabPage page = NewPage("Essentials");
            page.Controls.Add(NewSection("Combat", 18, 18));
            godMode.Text = "God Mode (health + shell health)";
            godMode.SetBounds(22, 52, 260, 28);
            infiniteAbilities.Text = "Infinite Abilities";
            infiniteAbilities.SetBounds(310, 52, 190, 28);
            infiniteHeals.Text = "Infinite Healing Charges";
            infiniteHeals.SetBounds(530, 52, 230, 28);
            page.Controls.Add(godMode); page.Controls.Add(infiniteAbilities); page.Controls.Add(infiniteHeals);

            page.Controls.Add(NewSection("Reward modifiers", 18, 101));
            AddModifier(page, goldEnabled, goldMultiplier, "Gold multiplier", 22, 137);
            AddModifier(page, gloomEnabled, gloomMultiplier, "Gloom multiplier", 300, 137);
            AddModifier(page, criticalEnabled, criticalChance, "Critical chance %", 578, 137);

            page.Controls.Add(NewSection("Set exact inventory amount", 18, 191));
            AddExactItemRow(page, "Gloom", "ID_Gloom_C", 22, 228, 10000);
            AddExactItemRow(page, "Gold", "ID_Gold_C", 300, 228, 10000);
            AddExactItemRow(page, "Glimpses", "ID_Glimpses_C", 578, 228, 100);

            page.Controls.Add(NewSection("Exploration", 18, 290));
            page.Controls.Add(NewLabel("Movement speed", 22, 330, 145, 26, 10F, FontStyle.Bold));
            speed.SetBounds(162, 321, 390, 48);
            speed.Minimum = 10; speed.Maximum = 30; speed.Value = 10; speed.TickFrequency = 5;
            page.Controls.Add(speed);
            speedValue.Text = "1.0×"; speedValue.SetBounds(570, 330, 75, 26); speedValue.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            page.Controls.Add(speedValue);
            speed.ValueChanged += delegate
            {
                speedValue.Text = (speed.Value / 10.0).ToString("0.0") + "×";
                if (!tabs.Enabled) return;
                try { movementHook.SetMultiplier(speed.Value / 10.0f); SetStatus("Movement speed applied; hook signature verified.", true); }
                catch (Exception ex) { SetStatus("Movement control refused: " + ex.Message, false); }
            };
            Label note = NewLabel("No stamina toggle: this game does not use a normal stamina bar. Fall-damage bypass is omitted by design.", 22, 387, 810, 38, 9F, FontStyle.Regular);
            note.ForeColor = Color.Silver; page.Controls.Add(note);
            tabs.TabPages.Add(page);
        }

        private void BuildProgressionTab()
        {
            TabPage page = NewPage("Progression");
            page.Controls.Add(NewSection("Shell progression", 18, 17));
            page.Controls.Add(NewLabel("Available Shell Points", 22, 53, 180, 28, 10F, FontStyle.Bold));
            page.Controls.Add(NewAction("+1", 210, 50, 65, delegate { QueueInt("S_AddShellPoints", 1, 1, "Shell Points"); }));
            page.Controls.Add(NewAction("+5", 282, 50, 65, delegate { QueueInt("S_AddShellPoints", 5, 1, "Shell Points"); }));
            page.Controls.Add(NewAction("+15", 354, 50, 70, delegate { QueueInt("S_AddShellPoints", 15, 1, "Shell Points"); }));
            page.Controls.Add(NewLabel("Spend or refund them through the normal Shell skill screen.", 444, 53, 400, 28, 9F, FontStyle.Regular));

            page.Controls.Add(NewSection("Ova", 18, 99));
            page.Controls.Add(NewLabel("Add carried Ova", 22, 136, 145, 28, 10F, FontStyle.Bold));
            ovaAmount.SetBounds(170, 133, 90, 29); page.Controls.Add(ovaAmount);
            page.Controls.Add(NewAction("Add", 270, 132, 80, delegate { QueueInt("S_AddOvums", (int)ovaAmount.Value, 1, "Carried Ova"); }));
            Label ovaNote = NewLabel("This changes carried Ova only. Deposit it at the intended hub location; deposited progression is deliberately untouched.", 370, 132, 470, 47, 9F, FontStyle.Regular);
            ovaNote.ForeColor = Color.Khaki; page.Controls.Add(ovaNote);

            page.Controls.Add(NewSection("Weapon and healing upgrades", 18, 194));
            page.Controls.Add(NewLabel("Level delta", 22, 230, 95, 28, 10F, FontStyle.Bold));
            upgradeDelta.SetBounds(116, 227, 70, 29); page.Controls.Add(upgradeDelta);
            page.Controls.Add(NewAction("Weapon level", 203, 226, 125, delegate { QueueInt("S_AddWeaponLevel", (int)upgradeDelta.Value, 1, "Weapon level"); }));
            page.Controls.Add(NewAction("Sidearm level", 338, 226, 125, delegate { QueueInt("S_AddSidearmLevel", (int)upgradeDelta.Value, 1, "Sidearm level"); }));
            page.Controls.Add(NewAction("Healing capacity +1", 487, 226, 150, delegate { QueueInt("S_HealingChargeCapacityUpgrade", 1, 1, "Healing capacity"); }));
            page.Controls.Add(NewAction("Healing efficiency +1", 647, 226, 170, delegate { QueueInt("S_HealingChargeEfficiencyUpgrade", 1, 1, "Healing efficiency"); }));

            page.Controls.Add(NewSection("Currently equipped Tarstones", 18, 292));
            tarstoneSummary.Text = "Tarstones load after entering the world.";
            tarstoneSummary.SetBounds(22, 328, 400, 28); page.Controls.Add(tarstoneSummary);
            page.Controls.Add(NewLabel("Target level", 430, 328, 90, 28, 10F, FontStyle.Bold));
            tarstoneLevel.SetBounds(521, 325, 60, 29); page.Controls.Add(tarstoneLevel);
            page.Controls.Add(NewAction("Set all equipped", 592, 324, 140, delegate
            {
                string message;
                bool ok = tarstones.TrySetEquippedLevel((int)tarstoneLevel.Value, out message);
                tarstoneSummary.Text = tarstones.GetSummary();
                SetStatus(message, ok);
            }));
            page.Controls.Add(NewAction("Increase +1", 742, 324, 105, delegate { QueueVoid("S_TarstoneLevelIncrementall", 1, "Equipped Tarstones"); }));
            Label tarNote = NewLabel("Displayed levels 1–3 are mapped to the game’s saved equipped-Tarstone records. Re-equip once if an open menu has cached the old effect.", 22, 371, 820, 46, 9F, FontStyle.Regular);
            tarNote.ForeColor = Color.Silver; page.Controls.Add(tarNote);
            tabs.TabPages.Add(page);
        }

        private void BuildMaterialsTab()
        {
            TabPage page = NewPage("Materials");
            page.Controls.Add(NewSection("Set exact material amount", 18, 18));
            page.Controls.Add(NewLabel("Amount", 22, 56, 70, 28, 10F, FontStyle.Bold));
            materialAmount.SetBounds(92, 53, 135, 29); page.Controls.Add(materialAmount);
            Label note = NewLabel("Existing duplicate stacks are normalized. If an item has never been owned, the game-native inventory path creates it.", 247, 54, 590, 42, 9F, FontStyle.Regular);
            note.ForeColor = Color.Silver; page.Controls.Add(note);

            AddMaterialButton(page, "Tarcores", "ID_Tarcore_C", 22, 125);
            AddMaterialButton(page, "Ventrium", "ID_TFM_01_Ventrium_C", 222, 125);
            AddMaterialButton(page, "Laterite", "ID_TFM_02_Laterite_C", 422, 125);
            AddMaterialButton(page, "Dorsalite", "ID_TFM_03_Dorsalite_C", 622, 125);
            AddMaterialButton(page, "Thoracium", "ID_TFM_04_Thoracium_C", 122, 185);
            AddMaterialButton(page, "Thoracium Prime", "ID_TFM_05_Thoracium_Prime_C", 422, 185);

            page.Controls.Add(NewSection("Notes", 18, 272));
            Label warning = NewLabel("Use only what you want to skip. Setting upgrade materials does not auto-spend them, unlock content, or alter Ova deposited at the hub.", 22, 311, 820, 55, 10F, FontStyle.Regular);
            warning.ForeColor = Color.Khaki; page.Controls.Add(warning);
            tabs.TabPages.Add(page);
        }

        private void BuildMapTab()
        {
            TabPage page = NewPage("Map Reveal");
            page.Controls.Add(NewSection("Reveal selected map information", 18, 18));
            Label note = NewLabel("These are the game’s own reveal actions and can persist in your save. Category buttons make it possible to avoid unwanted spoilers.", 22, 54, 820, 48, 9F, FontStyle.Regular);
            note.ForeColor = Color.Khaki; page.Controls.Add(note);

            string[,] entries =
            {
                { "Beacons", "S_MapReveal_Beacons" }, { "Dungeons", "S_MapReveal_Dungeons" },
                { "Corrupted Trial Statues", "S_MapReveal_EvilStatues" }, { "Fragments", "S_MapReveal_Fragment" },
                { "Gates", "S_MapReveal_Gates" }, { "Hub", "S_MapReveal_HUB" },
                { "Shell objectives", "S_MapReveal_ShellObjectives" }, { "Sidearm objectives", "S_MapReveal_SidearmObjectives" },
                { "Traversal", "S_MapReveal_Traversal" }, { "Weapon objectives", "S_MapReveal_WeaponObjectives" }
            };
            for (int i = 0; i < entries.GetLength(0); i++)
            {
                int column = i % 3, row = i / 3;
                string label = entries[i, 0], function = entries[i, 1];
                page.Controls.Add(NewAction(label, 22 + column * 274, 118 + row * 55, 245, delegate { QueueVoid(function, 1, label); }));
            }

            Button all = NewAction("REVEAL EVERYTHING", 296, 352, 290, delegate
            {
                DialogResult answer = MessageBox.Show(this,
                    "Reveal every supported map category? This may persist and expose objectives.",
                    "Confirm full map reveal", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer == DialogResult.Yes) QueueVoid("S_MapReveal_All", 1, "Full map");
            });
            all.BackColor = Color.FromArgb(92, 54, 45); page.Controls.Add(all);
            tabs.TabPages.Add(page);
        }

        private void AddExactItemRow(TabPage page, string label, string itemClass, int x, int y, int initial)
        {
            page.Controls.Add(NewLabel(label, x, y + 2, 82, 28, 10F, FontStyle.Bold));
            NumericUpDown amount = NewNumber(0, 99999999, initial);
            amount.SetBounds(x + 82, y, 105, 29); page.Controls.Add(amount);
            page.Controls.Add(NewAction("Set", x + 193, y - 1, 70, delegate { SetItem(itemClass, (int)amount.Value, label); }));
        }

        private void AddMaterialButton(TabPage page, string label, string itemClass, int x, int y)
        {
            page.Controls.Add(NewAction("Set " + label, x, y, 170, delegate { SetItem(itemClass, (int)materialAmount.Value, label); }));
        }

        private void AddModifier(TabPage page, CheckBox enabled, NumericUpDown value, string text, int x, int y)
        {
            enabled.Text = text; enabled.SetBounds(x, y, 165, 28);
            value.SetBounds(x + 170, y, 62, 28);
            page.Controls.Add(enabled); page.Controls.Add(value);
        }

        private void SetItem(string itemClass, int amount, string label)
        {
            try
            {
                string message;
                if (inventory.TrySetExistingItemCount(itemClass, amount, out message))
                {
                    SetStatus(label + " set to " + amount + ". Reopen the inventory if its counter is already visible.", true);
                    return;
                }
                if (amount == 0) { SetStatus(label + " is not in the inventory, so it is already zero.", true); return; }
                IntPtr manager, itemDefinition;
                if (!inventory.TryGetCreationTargets(itemClass, out manager, out itemDefinition))
                {
                    SetStatus("Could not resolve " + label + " or the active player inventory.", false);
                    return;
                }
                movementHook.QueueAddItem(manager, itemDefinition, amount);
                SetStatus(label + " creation queued. Move briefly, then reopen the inventory.", true);
            }
            catch (Exception ex) { SetStatus(label + " action refused: " + ex.Message, false); }
        }

        private void QueueInt(string function, int value, int repeat, string label)
        {
            string message;
            bool ok = gameFunctions.TryQueueInt(movementHook, function, value, repeat, out message);
            SetStatus(ok ? label + " action queued. Move briefly to apply it." : message, ok);
        }

        private void QueueVoid(string function, int repeat, string label)
        {
            string message;
            bool ok = gameFunctions.TryQueueVoid(movementHook, function, repeat, out message);
            SetStatus(ok ? label + " action queued. Move briefly to apply it." : message, ok);
        }

        private void RefreshState()
        {
            Process[] matches;
            try { matches = Process.GetProcessesByName(ProcessName); }
            catch { matches = new Process[0]; }
            if (matches.Length == 0)
            {
                if (attachedPid != 0) Detach();
                Lock("Waiting for Mortal Shell II…", "Expected process: " + ProcessName + ".exe", "No process attached; no writes performed.");
                state.ForeColor = Color.Khaki;
                return;
            }

            Process process = matches[0];
            string blocked = FindBlockedModule(process);
            if (blocked != null)
            {
                Lock("REFUSED: anti-cheat module loaded (" + blocked + ").", "Trainer is fail-closed.", "All controls remain disabled.");
                return;
            }

            string path, hash;
            try { path = process.MainModule.FileName; hash = Sha256(path); }
            catch (Exception ex) { Lock("Cannot inspect the game process.", ex.Message, "All controls remain disabled."); return; }
            if (!String.Equals(hash, SupportedSha256, StringComparison.OrdinalIgnoreCase))
            {
                Lock("Unsupported game build — controls locked.", "SHA-256: " + hash, "Expected Day 1 CL92086. No writes performed.");
                return;
            }

            if (attachedPid != process.Id)
            {
                try
                {
                    Detach();
                    movementHook.Attach(process);
                    playerStats.Attach(process);
                    inventory.Attach(process);
                    gameFunctions.Attach(process);
                    tarstones.Attach(process);
                    attachedPid = process.Id;
                }
                catch (Exception ex) { Detach(); Lock("Could not attach the verified profile.", ex.Message, "No controls were enabled."); return; }
            }

            state.Text = "Supported Day 1 build detected (PID " + process.Id + ")";
            state.ForeColor = Color.LightGreen;
            build.Text = path + Environment.NewLine + "SHA-256 verified.";
            safety.Text = "Offline guard passed. Actions are exact-build checked; movement hooks are signature-checked and reversible.";
            tabs.Enabled = playerStats.HasPlayer && gameFunctions.HasPlayerController;
            if (tabs.Enabled) tarstoneSummary.Text = tarstones.GetSummary();
            else status.Text = "Enter the game world; player components are still loading.";
        }

        private void Lock(string stateText, string buildText, string safetyText)
        {
            state.Text = stateText; state.ForeColor = Color.Salmon;
            build.Text = buildText; safety.Text = safetyText; tabs.Enabled = false;
        }

        private void Detach()
        {
            timer.Stop();
            movementHook.Dispose(); playerStats.Dispose(); inventory.Dispose(); gameFunctions.Dispose(); tarstones.Dispose();
            attachedPid = 0;
            if (!closing && !IsDisposed) timer.Start();
        }

        private void SetStatus(string message, bool success)
        {
            status.Text = message;
            status.ForeColor = success ? Color.LightGreen : Color.Salmon;
        }

        private TabPage NewPage(string title)
        {
            TabPage page = new TabPage(title);
            page.BackColor = Color.FromArgb(31, 32, 36); page.ForeColor = Color.Gainsboro; page.Padding = new Padding(10);
            return page;
        }

        private Label NewSection(string text, int x, int y)
        {
            Label label = NewLabel(text, x, y, 500, 28, 11F, FontStyle.Bold);
            label.ForeColor = Color.FromArgb(220, 184, 105); return label;
        }

        private Label NewLabel(string text, int x, int y, int width, int height, float size, FontStyle style)
        {
            Label label = new Label(); label.Text = text; label.SetBounds(x, y, width, height);
            label.Font = new Font("Segoe UI", size, style); return label;
        }

        private Button NewAction(string text, int x, int y, int width, Action action)
        {
            Button button = new Button(); button.Text = text; button.SetBounds(x, y, width, 32);
            button.BackColor = Color.FromArgb(51, 53, 59); button.ForeColor = Color.Gainsboro; button.FlatStyle = FlatStyle.Flat;
            button.Click += delegate { try { action(); } catch (Exception ex) { SetStatus("Action refused: " + ex.Message, false); } };
            return button;
        }

        private static NumericUpDown NewNumber(decimal minimum, decimal maximum, decimal value)
        {
            NumericUpDown number = new NumericUpDown(); number.Minimum = minimum; number.Maximum = maximum; number.Value = value;
            number.DecimalPlaces = 0; number.Increment = 1; number.ThousandsSeparator = true; return number;
        }

        private static string FindBlockedModule(Process target)
        {
            try
            {
                foreach (ProcessModule module in target.Modules)
                    if (BlockedModuleFragments.Any(x => module.ModuleName.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) return module.ModuleName;
            }
            catch { }
            return null;
        }

        private static string Sha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
    }
}
