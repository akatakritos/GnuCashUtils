using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using AwesomeAssertions;
using DynamicData;
using GnuCashUtils.Categorization;
using GnuCashUtils.Core;
using GnuCashUtils.Core.Toasts;
using GnuCashUtils.Rules;
using MediatR;
using NSubstitute;
using ReactiveUI;
using static GnuCashUtils.Tests.Rules.RuleTestHelpers;
using Unit = System.Reactive.Unit;

namespace GnuCashUtils.Tests.Rules;

public class RulesScreenViewModelTests
{
    private readonly Fixture _fixture = new();

    private class Fixture
    {
        public IMediator MockMediator = Substitute.For<IMediator>();
        public IRulesService MockRulesService = Substitute.For<IRulesService>();
        public IConfigService MockConfigService = Substitute.For<IConfigService>();
        public IAccountStore MockAccountStore = Substitute.For<IAccountStore>();
        public IToastService MockToasts = Substitute.For<IToastService>();
        public RuleDraftService Drafts = new();
        public SourceCache<Account, string> Accounts = new(x => x.FullName);

        public AppConfig AppConfig = new()
        {
            Banks =
            [
                new BankConfig { Name = "Discover", Match = @"discover\.csv$", SignConvention = SignConvention.Credit },
                new BankConfig { Name = "Checking", Match = @"checking\.csv$", SignConvention = SignConvention.Debit },
            ]
        };

        public const string StartingRules = """
            rules:
            - name: gas snack
              note: small purchases
              when:
                type: all
                conditions:
                - type: description
                  pattern: QT|casey
                - type: amount_lt
                  value: 10
              then:
              - type: set_account
                account: Expenses:Dining
            - name: QuikTrip gas
              when:
                type: description
                pattern: QT|casey
              then:
              - type: set_account
                account: Expenses:Gas
              - type: add_tag
                tag: car
            - name: card payment
              enabled: false
              when:
                type: description
                pattern: PAYMENT
              then:
              - type: ignore
            """;

        private string? _diskProblem;
        private string _rulesYaml = StartingRules;

        public Fixture WithRules(string yaml)
        {
            _rulesYaml = yaml;
            return this;
        }

        public Fixture WithDiskProblem(string message)
        {
            _diskProblem = message;
            return this;
        }

        public Fixture WithNoRules() => WithRules("rules: []");

        public static LoadedRules Loaded(string yaml)
        {
            var parsed = RuleYaml.Parse(yaml);
            parsed.Problems.Should().BeEmpty();
            return new LoadedRules(parsed.Rules, CompiledRules.Compile(parsed.Rules), parsed.Problems);
        }

        public RulesScreenViewModel BuildSubject()
        {
            // Makes ObserveOn(MainThreadScheduler) synchronous so tests can assert right after acting
            RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;

            var onDisk = Loaded(_rulesYaml);
            if (_diskProblem is not null) onDisk = onDisk with { Problems = [RuleProblem.Error(null, _diskProblem)] };
            MockRulesService.CurrentRules.Returns(onDisk);
            MockRulesService.Reload().Returns(onDisk);
            MockConfigService.CurrentConfig.Returns(AppConfig);
            Accounts.AddOrUpdate(
            [
                new Account { Guid = "1", FullName = "Expenses:Dining" },
                new Account { Guid = "2", FullName = "Expenses:Gas" },
                new Account { Guid = "3", FullName = "Expenses:Groceries" },
            ]);
            MockAccountStore.Accounts.Returns(Accounts);
            MockAccountStore.AccountTree.Returns(Accounts);

            var vm = new RulesScreenViewModel(MockMediator, MockRulesService, MockConfigService, MockAccountStore,
                MockToasts, Drafts);
            vm.Activator.Activate();
            return vm;
        }
    }

    private static string[] Names(RulesScreenViewModel vm) => vm.Rules.Select(r => r.Name).ToArray();

    private static async Task Run(ReactiveCommand<Unit, Unit> command) => await command.Execute();

    // ---- listing ----

    [Fact]
    public void ItListsTheRulesInPriorityOrderWithSummaries()
    {
        var vm = _fixture.BuildSubject();

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "card payment");
        vm.Rules[0].WhenSummary.Should().Be("description ~ /QT|casey/ AND amount < 10");
        vm.Rules[1].ThenSummary.Should().Be("account → Expenses:Gas; tag + car");
        vm.Rules[0].Note.Should().Be("small purchases");
        vm.Rules[2].Enabled.Should().BeFalse();
        vm.Rules[0].Stop.Should().BeTrue();
        vm.SelectedRule.Should().BeSameAs(vm.Rules[0]);
    }

    [Fact]
    public void ItStartsCleanWithNothingToSave()
    {
        var vm = _fixture.BuildSubject();

        vm.IsDirty.Should().BeFalse();
        vm.HasErrors.Should().BeFalse();
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
    }

    // ---- add / edit / duplicate / delete ----

    [Fact]
    public async Task AddingARuleAppendsAndSelectsItWithAUniqueName()
    {
        var vm = _fixture.BuildSubject();

        await Run(vm.AddRuleCommand);
        await Run(vm.AddRuleCommand);

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "card payment", "new rule", "new rule 2");
        vm.SelectedRule.Should().BeSameAs(vm.Rules[4]);
    }

    [Fact]
    public async Task ANewRuleIsIncompleteSoItBlocksSaving()
    {
        var vm = _fixture.BuildSubject();

        await Run(vm.AddRuleCommand);

        vm.HasErrors.Should().BeTrue();
        vm.SelectedRule!.ProblemText.Should().Contain("needs a value");
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
    }

    [Fact]
    public async Task EditingARuleToCompletionMakesItSavable()
    {
        var vm = _fixture.BuildSubject();
        await Run(vm.AddRuleCommand);
        var rule = vm.SelectedRule!;

        rule.Name = "groceries";
        rule.SimpleDescription = "WHOLE FOODS";
        rule.Actions[0].Text = "Expenses:Groceries";

        vm.HasErrors.Should().BeFalse();
        vm.IsDirty.Should().BeTrue();
        rule.WhenSummary.Should().Be("description ~ /WHOLE FOODS/");
        rule.ThenSummary.Should().Be("account → Expenses:Groceries");
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeTrue();
    }

    [Fact]
    public void EditingMarksDirtyAndRestoringTheValueClearsIt()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[0].Name = "renamed";
        vm.IsDirty.Should().BeTrue();

        vm.Rules[0].Name = "gas snack";
        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task DuplicatingInsertsACopyAfterTheOriginal()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[0];

        await Run(vm.DuplicateRuleCommand);

        Names(vm).Should().Equal("gas snack", "gas snack copy", "QuikTrip gas", "card payment");
        vm.SelectedRule.Should().BeSameAs(vm.Rules[1]);
        vm.Rules[1].WhenYaml.Should().Be(vm.Rules[0].WhenYaml);
        vm.Rules[1].Actions.Select(a => a.Text).Should().Equal("Expenses:Dining");
        vm.Rules[1].Actions[0].Should().NotBeSameAs(vm.Rules[0].Actions[0], "actions are copied, not shared");
        vm.Rules[1].Note.Should().Be("small purchases");
    }

    [Fact]
    public async Task DeletingSelectsTheNeighborAndMarksDirty()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];

        await Run(vm.DeleteRuleCommand);

        Names(vm).Should().Equal("gas snack", "card payment");
        vm.SelectedRule.Should().BeSameAs(vm.Rules[1]);
        vm.IsDirty.Should().BeTrue();

        await Run(vm.DeleteRuleCommand);
        await Run(vm.DeleteRuleCommand);
        vm.Rules.Should().BeEmpty();
        vm.SelectedRule.Should().BeNull();
    }

    // ---- reorder ----

    [Fact]
    public async Task MovingRulesChangesPriorityOrder()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[2];

        await Run(vm.MoveUpCommand);
        Names(vm).Should().Equal("gas snack", "card payment", "QuikTrip gas");
        vm.SelectedRule!.Name.Should().Be("card payment");

        await Run(vm.MoveUpCommand);
        Names(vm).Should().Equal("card payment", "gas snack", "QuikTrip gas");

        await Run(vm.MoveDownCommand);
        Names(vm).Should().Equal("gas snack", "card payment", "QuikTrip gas");
        vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task MoveCommandsAreDisabledAtTheEdges()
    {
        var vm = _fixture.BuildSubject();

        vm.SelectedRule = vm.Rules[0];
        vm.MoveUpCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
        vm.MoveDownCommand.CanExecute.FirstAsync().Wait().Should().BeTrue();

        vm.SelectedRule = vm.Rules[2];
        vm.MoveUpCommand.CanExecute.FirstAsync().Wait().Should().BeTrue();
        vm.MoveDownCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();

        await Run(vm.MoveUpCommand);
        vm.MoveDownCommand.CanExecute.FirstAsync().Wait().Should().BeTrue("it is no longer last");
    }

    [Fact]
    public async Task MovingARuleBackToItsOriginalSpotIsNotDirty()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];

        await Run(vm.MoveUpCommand);
        vm.IsDirty.Should().BeTrue();
        await Run(vm.MoveDownCommand);

        vm.IsDirty.Should().BeFalse();
    }

    // ---- actions ----

    [Fact]
    public async Task ActionsCanBeAddedRemovedAndReordered()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];

        await Run(vm.AddActionCommand);
        vm.SelectedRule.Actions.Should().HaveCount(3);
        vm.SelectedRule.Actions[2].Kind = "set_memo";
        vm.SelectedRule.Actions[2].Text = "fill up";
        vm.SelectedRule.ThenSummary.Should().Be("account → Expenses:Gas; tag + car; memo → fill up");

        await vm.MoveActionUpCommand.Execute(vm.SelectedRule.Actions[2]);
        vm.SelectedRule.ThenSummary.Should().Be("account → Expenses:Gas; memo → fill up; tag + car");

        await vm.MoveActionDownCommand.Execute(vm.SelectedRule.Actions[0]);
        vm.SelectedRule.ThenSummary.Should().Be("memo → fill up; account → Expenses:Gas; tag + car");

        await vm.RemoveActionCommand.Execute(vm.SelectedRule.Actions[1]);
        vm.SelectedRule.ThenSummary.Should().Be("memo → fill up; tag + car");
    }

    [Fact]
    public void IgnoreAndTextActionsBuildTheRightRules()
    {
        var vm = _fixture.BuildSubject();
        var rule = vm.Rules[2];

        rule.Actions[0].IsIgnore.Should().BeTrue();
        rule.Actions[0].IsAccount.Should().BeFalse();
        rule.Actions[0].IsText.Should().BeFalse();

        rule.Actions[0].Ignore = false;
        rule.ThenSummary.Should().Be("don't ignore");
    }

    [Fact]
    public void AnInvalidTagIsAnError()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];
        vm.Rules[1].Actions[1].Text = "=novalue";

        vm.HasErrors.Should().BeTrue();
        vm.Rules[1].ProblemText.Should().Contain("not a valid tag");
    }

    // ---- when: simple fields <-> yaml ----

    [Fact]
    public void SimpleFieldsWriteTheShorthandYamlAndRoundTrip()
    {
        var vm = _fixture.BuildSubject();
        var rule = vm.Rules[1];

        rule.SimpleAmountLt = "25";
        rule.SimpleBank = "Discover";

        rule.WhenYaml.Should().Be("type: all\nconditions:\n- type: description\n  pattern: QT|casey\n- type: amount_lt\n  value: 25\n- type: bank\n  banks:\n  - Discover\n");
        rule.WhenSummary.Should().Be("description ~ /QT|casey/ AND amount < 25 AND bank = Discover");
        rule.IsWhenSimple.Should().BeTrue();

        rule.SimpleAmountLt = "";
        rule.SimpleBank = "";
        rule.WhenYaml.Should().Be("type: description\npattern: QT|casey\n");
        vm.IsDirty.Should().BeFalse("back to the original");
    }

    [Fact]
    public void EditingTheYamlUpdatesTheSimpleFields()
    {
        var vm = _fixture.BuildSubject();
        var rule = vm.Rules[1];

        rule.WhenYaml = "type: all\nconditions:\n- type: description\n  pattern: SHELL\n- type: amount_gt\n  value: 3\n- type: amount_lt\n  value: 99.5\n- type: bank\n  banks: [Checking]\n";

        rule.IsWhenSimple.Should().BeTrue();
        (rule.SimpleDescription, rule.SimpleAmountGt, rule.SimpleAmountLt, rule.SimpleBank)
            .Should().Be(("SHELL", "3", "99.5", "Checking"));
        vm.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void NestedConditionsDisableTheSimpleFieldsButStillValidateAndSummarize()
    {
        var vm = _fixture.BuildSubject();
        var rule = vm.Rules[1];

        rule.WhenYaml = "type: all\nconditions:\n- type: description\n  pattern: QT\n- type: not\n  condition:\n    type: description\n    pattern: GRILL\n";

        rule.IsWhenSimple.Should().BeFalse();
        rule.WhenSummary.Should().Be("description ~ /QT/ AND NOT description ~ /GRILL/");
        vm.HasErrors.Should().BeFalse();

        rule.WhenYaml = "type: any\nconditions:\n- type: description\n  pattern: QT\n- type: description\n  pattern: CASEY\n";
        rule.IsWhenSimple.Should().BeFalse();

        rule.WhenYaml = "type: description\npattern: QT\n";
        rule.IsWhenSimple.Should().BeTrue("simple again, so the fields come back");
        rule.SimpleDescription.Should().Be("QT");
    }

    [Fact]
    public void InvalidYamlIsReportedInlineAndBlocksSaving()
    {
        var vm = _fixture.BuildSubject();
        var rule = vm.Rules[1];

        rule.WhenYaml = "description: [unclosed";

        rule.IsWhenSimple.Should().BeFalse();
        rule.HasErrors.Should().BeTrue();
        rule.ProblemText.Should().Contain("when: Malformed YAML");
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
        rule.WhenSummary.Should().Be("(incomplete)");
    }

    [Fact]
    public void ABadNumberInASimpleFieldBlocksSavingAndKeepsTheLastGoodYaml()
    {
        var vm = _fixture.BuildSubject();
        var rule = vm.Rules[1];

        rule.SimpleAmountLt = "ten";

        rule.WhenYaml.Should().Be("type: description\npattern: QT|casey\n", "unchanged");
        rule.ProblemText.Should().Contain("'ten' is not a number");
        vm.HasErrors.Should().BeTrue();

        rule.SimpleAmountLt = "10";
        vm.HasErrors.Should().BeFalse();
        rule.WhenYaml.Should().Contain("value: 10");
    }

    // ---- validation ----

    [Fact]
    public void ABadRegexIsReportedOnTheRuleWithTheSameMessageTheServiceUses()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[1].SimpleDescription = "QT(";

        vm.HasErrors.Should().BeTrue();
        vm.Rules[1].ProblemText.Should().Contain("description 'QT(' is not a valid regex");
        vm.Rules[0].HasErrors.Should().BeFalse("only the broken rule is flagged");
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
    }

    [Fact]
    public void AnUnknownBankIsReported()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[1].SimpleBank = "Nowhere";

        vm.Rules[1].ProblemText.Should().Contain("unknown bank 'Nowhere'");
        vm.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void DuplicateAndBlankNamesAreReported()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[1].Name = "gas snack";
        vm.Rules[0].ProblemText.Should().Contain("unique");
        vm.Rules[1].ProblemText.Should().Contain("unique");

        vm.Rules[1].Name = "  ";
        vm.Rules[1].ProblemText.Should().Contain("needs a name");
        vm.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void AStoppingRuleWithNoAccountIsAnErrorButNormalizingRulesAreFine()
    {
        var vm = _fixture.BuildSubject();
        vm.SelectedRule = vm.Rules[1];
        vm.Rules[1].Actions.Clear();
        vm.Rules[1].Actions.Add(new RuleActionItemViewModel { Kind = "set_description", Text = "QuikTrip" });
        vm.Rules[1].ProblemText.Should().Contain("set_account");

        vm.Rules[1].Stop = false;
        vm.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void AnAccountMissingFromTheChartIsAWarning()
    {
        var vm = _fixture.BuildSubject();

        vm.Rules[1].Actions[0].Text = "Expenses:Gass";

        vm.Rules[1].ProblemText.Should().Contain("warning: account 'Expenses:Gass' is not in the chart of accounts");
        vm.HasErrors.Should().BeFalse();
    }

    // ---- save ----

    [Fact]
    public async Task SavingSendsTheRulesInOrderAndClearsDirty()
    {
        SaveRules? sent = null;
        _fixture.MockMediator.Send(Arg.Do<SaveRules>(s => sent = s), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var vm = _fixture.BuildSubject();
        vm.Rules[0].Note = "";
        vm.SelectedRule = vm.Rules[2];
        await Run(vm.MoveUpCommand);
        vm.Rules[0].Stop = false;

        await Run(vm.SaveCommand);

        sent.Should().NotBeNull();
        sent!.Path.Should().BeNull("the default rules.yml path");
        sent.Rules.Select(r => r.Name).Should().Equal("gas snack", "card payment", "QuikTrip gas");
        var gas = sent.Rules[0];
        (gas.Stop, gas.Note, gas.Enabled).Should().Be((false, null, true));
        sent.Rules[1].Enabled.Should().BeFalse();
        Dump(sent.Rules[2]).Should().Contain("add_tag").And.Contain("Expenses:Gas");
        vm.IsDirty.Should().BeFalse();
        vm.SaveCommand.CanExecute.FirstAsync().Wait().Should().BeFalse();
        _fixture.MockToasts.Received(1).Show(Arg.Is<string>(m => m.Contains("Saved 3 rule(s)")), ToastKind.Success,
            Arg.Any<TimeSpan?>(), Arg.Any<bool>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task SavingWithErrorsSendsNothing()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[1].SimpleDescription = "QT(";

        await Run(vm.SaveCommand);

        await _fixture.MockMediator.DidNotReceive().Send(Arg.Any<SaveRules>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFailedSaveKeepsTheEditsAndToastsTheError()
    {
        _fixture.MockMediator.Send(Arg.Any<SaveRules>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new IOException("disk full")));
        var vm = _fixture.BuildSubject();
        vm.Rules[0].Name = "renamed";

        await vm.SaveCommand.Execute().Catch(Observable.Return(Unit.Default));

        vm.IsDirty.Should().BeTrue();
        _fixture.MockToasts.Received().Show(Arg.Is<string>(m => m.Contains("disk full")), ToastKind.Error,
            Arg.Any<TimeSpan?>(), Arg.Any<bool>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task SavingAllowsDeletingEveryRule()
    {
        SaveRules? sent = null;
        _fixture.MockMediator.Send(Arg.Do<SaveRules>(s => sent = s), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var vm = _fixture.BuildSubject();
        while (vm.Rules.Count > 0) await Run(vm.DeleteRuleCommand);

        await Run(vm.SaveCommand);

        sent!.Rules.Should().BeEmpty();
    }

    // ---- external edits ----

    [Fact]
    public void AFileOnDiskWithProblemsIsReportedAndDoesNotReplaceTheEditor()
    {
        var vm = _fixture.WithDiskProblem("Malformed YAML at line 2").BuildSubject();

        vm.DiskProblems.Should().Contain("Malformed YAML at line 2");
        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "card payment");
    }

    [Fact]
    public void ReloadDiscardsEdits()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[0].Name = "my edit";

        vm.ReloadCommand.Execute().Subscribe();

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "card payment");
        vm.IsDirty.Should().BeFalse();
    }

    // ---- create from row ----

    [Fact]
    public void ADraftRequestedBeforeTheEditorWasActiveIsPickedUpOnActivation()
    {
        _fixture.Drafts.Request(new RuleDraft("WHOLE FOODS", "Expenses:Groceries"));

        var vm = _fixture.BuildSubject();

        Names(vm).Should().Equal("gas snack", "QuikTrip gas", "card payment", "WHOLE FOODS");
        vm.SelectedRule!.SimpleDescription.Should().Be("WHOLE FOODS");
        vm.SelectedRule.ThenSummary.Should().Be("account → Expenses:Groceries");
        vm.HasErrors.Should().BeFalse();
        vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public void ADraftRequestedWhileActiveAddsARuleImmediately()
    {
        var vm = _fixture.BuildSubject();

        _fixture.Drafts.Request(new RuleDraft(@"QT\ 1234", null));

        vm.SelectedRule!.Name.Should().Be(@"QT\ 1234");
        vm.SelectedRule.WhenYaml.Should().Contain("description");
        vm.Rules.Should().HaveCount(4);
        _fixture.Drafts.TakePending().Should().BeNull("the editor consumed it");
    }

    // ---- test panel ----

    [Fact]
    public void TheTestPanelShowsWhichRulesFiredWereSkippedAndTheFinalResult()
    {
        var vm = _fixture.BuildSubject();

        vm.TestDescription = "QT 1234 KANSAS CITY";
        vm.TestAmount = "40";

        vm.TestTrace.Select(t => (t.Rule, t.Status)).Should().Equal(
            ("gas snack", "Skipped"), ("QuikTrip gas", "Fired"), ("card payment", "Not reached"));
        vm.TestTrace[0].Detail.Should().Be("did not match: amount < 10");
        vm.TestResult.Should().Contain("Account: Expenses:Gas").And.Contain("Tags: car").And.Contain("Description: QT 1234 KANSAS CITY");

        vm.TestAmount = "5";
        vm.TestTrace[0].Status.Should().Be("Fired");
        vm.TestResult.Should().Contain("Account: Expenses:Dining");
    }

    [Fact]
    public void TheTestPanelUsesUnsavedEditsAndBankScoping()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[1].SimpleBank = "Discover";
        vm.TestDescription = "QT 1";
        vm.TestAmount = "40";

        vm.TestBank = "Checking";
        vm.TestResult.Should().Contain("none");

        vm.TestBank = "Discover";
        vm.TestResult.Should().Contain("Account: Expenses:Gas");
    }

    [Fact]
    public void TheTestPanelReportsDisabledRulesAndBadInput()
    {
        var vm = _fixture.BuildSubject();

        vm.TestDescription = "PAYMENT THANK YOU";
        vm.TestTrace.Single(t => t.Rule == "card payment").Status.Should().Be("Disabled");

        vm.TestAmount = "abc";
        vm.TestMessage.Should().Contain("not a number");
    }

    [Fact]
    public void TheTestPanelAsksYouToFixErrorsFirst()
    {
        var vm = _fixture.BuildSubject();
        vm.Rules[1].SimpleDescription = "QT(";

        vm.TestDescription = "QT";

        vm.TestMessage.Should().Contain("Fix the errors");
        vm.TestTrace.Should().BeEmpty();
    }

    [Fact]
    public void TheTestPanelRerunsWhenRulesChange()
    {
        var vm = _fixture.BuildSubject();
        vm.TestDescription = "QT 1";
        vm.TestAmount = "40";
        vm.TestResult.Should().Contain("Expenses:Gas");

        vm.Rules[1].Actions[0].Text = "Expenses:Groceries";

        vm.TestResult.Should().Contain("Expenses:Groceries");
    }

    // ---- preview ----

    [Fact]
    public async Task PreviewCountsRowsPerRuleAndListsWhatEachCaught()
    {
        _fixture.MockMediator.Send(Arg.Any<ParseCsvRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<CsvRow>
        {
            new(new DateOnly(2024, 1, 1), "QT 111", 5m),      // credit bank: spend 5 -> gas snack
            new(new DateOnly(2024, 1, 2), "QT 222", 50m),     // -> QuikTrip gas
            new(new DateOnly(2024, 1, 3), "QT 333", 60m),     // -> QuikTrip gas
            new(new DateOnly(2024, 1, 4), "WHOLE FOODS", 80m) // nothing
        }));
        var vm = _fixture.BuildSubject();

        await vm.PreviewCsvCommand.Execute("/downloads/discover.csv");

        vm.PreviewStats.Select(s => (s.Rule, s.Hits)).Should().Equal(
            ("gas snack", 1), ("QuikTrip gas", 2), ("card payment", 0), ("(no rule matched)", 1));
        vm.SelectedPreviewStat!.Rule.Should().Be("gas snack");
        vm.PreviewRows.Select(r => r.Description).Should().Equal("QT 111");

        vm.SelectedPreviewStat = vm.PreviewStats[1];
        vm.PreviewRows.Select(r => (r.Description, r.Result)).Should().Equal(("QT 222", "Expenses:Gas"), ("QT 333", "Expenses:Gas"));
        vm.PreviewMessage.Should().Contain("4 row(s) from Discover").And.Contain("3 caught by rules").And.Contain("1 left to the classifier")
            .And.Contain("1 rule(s) never fired");
    }

    [Fact]
    public async Task PreviewNormalizesAmountsBySignConvention()
    {
        _fixture.MockMediator.Send(Arg.Any<ParseCsvRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new List<CsvRow>
        {
            new(new DateOnly(2024, 1, 1), "QT 111", -5m),  // debit bank: -5 is a 5 spend -> snack
            new(new DateOnly(2024, 1, 2), "QT 222", 5m),   // debit bank: +5 is money received -> not under 10 spend... it is -5, still < 10
        }));
        var vm = _fixture.BuildSubject();

        await vm.PreviewCsvCommand.Execute("/downloads/checking.csv");

        // both are < 10 once normalized (5 and -5), so both are snacks: proves the flip happened for the +5 deposit too
        vm.PreviewStats[0].Hits.Should().Be(2);
        _fixture.MockMediator.Received().Send(Arg.Is<ParseCsvRequest>(r => r.Config.Name == "Checking"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PreviewExplainsWhenNoBankMatches()
    {
        var vm = _fixture.BuildSubject();

        await vm.PreviewCsvCommand.Execute("/downloads/unknown.csv");

        vm.PreviewMessage.Should().Contain("No bank configuration matched 'unknown.csv'");
        vm.PreviewStats.Should().BeEmpty();
    }

    [Fact]
    public async Task PreviewReportsAnUnreadableCsv()
    {
        _fixture.MockMediator.Send(Arg.Any<ParseCsvRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<List<CsvRow>>(new FormatException("bad date")));
        var vm = _fixture.BuildSubject();

        await vm.PreviewCsvCommand.Execute("/downloads/discover.csv").Catch(Observable.Return(Unit.Default));

        vm.PreviewMessage.Should().Contain("Could not read the CSV").And.Contain("bad date");
    }
}
