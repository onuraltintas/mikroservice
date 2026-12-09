using System.Text.Json;
using Ai.Domain;

namespace Ai.IntegrationTests.Unit;

/// <summary>ADR-005 rules that need no database, network or model.</summary>
public sealed class DomainRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_provider_is_ours_only_on_a_private_address_and_a_named_cloud_is_always_a_cloud()
    {
        Assert.Equal(ProviderHosting.SelfHosted, ProviderRules.HostingFor(ProviderKind.OpenAiCompatible, "http://localhost:11434/v1"));
        Assert.Equal(ProviderHosting.SelfHosted, ProviderRules.HostingFor(ProviderKind.OpenAiCompatible, "http://10.8.0.2:8000/v1"));
        Assert.Equal(ProviderHosting.SelfHosted, ProviderRules.HostingFor(ProviderKind.OpenAiCompatible, "http://192.168.1.20:8000/v1"));
        Assert.Equal(ProviderHosting.SelfHosted, ProviderRules.HostingFor(ProviderKind.OpenAiCompatible, "http://vllm:8000/v1"));
        Assert.Equal(ProviderHosting.Cloud, ProviderRules.HostingFor(ProviderKind.OpenAiCompatible, "https://gpu.example.com/v1"));
        Assert.Equal(ProviderHosting.Cloud, ProviderRules.HostingFor(ProviderKind.OpenAiCompatible, "http://8.8.8.8/v1"));
        // A named cloud stays a cloud even behind a private proxy address.
        Assert.Equal(ProviderHosting.Cloud, ProviderRules.HostingFor(ProviderKind.Anthropic, "http://10.0.0.5/v1"));
        Assert.Equal(ProviderHosting.Cloud, ProviderRules.HostingFor(ProviderKind.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai"));
    }

    [Fact]
    public void A_cloud_provider_needs_a_key_and_a_broken_address_is_refused()
    {
        Assert.Equal("Ai.ProviderKey", Assert.Throws<AiProblem>(() => AiProvider.Create("Claude", ProviderKind.Anthropic, "https://api.anthropic.com/v1", null, Now)).Code);
        Assert.Equal("Ai.ProviderUrl", Assert.Throws<AiProblem>(() => AiProvider.Create("GX10", ProviderKind.OpenAiCompatible, "10.8.0.2:8000", null, Now)).Code);
        var local = AiProvider.Create(" GX10 ", ProviderKind.OpenAiCompatible, "http://10.8.0.2:8000/v1/", null, Now);
        Assert.Equal("GX10", local.Name);
        Assert.Equal("http://10.8.0.2:8000/v1", local.BaseUrl);
        Assert.False(local.HasApiKey);
        var cloud = AiProvider.Create("Claude", ProviderKind.Anthropic, "https://api.anthropic.com/v1", "cipher", Now);
        Assert.Equal("Ai.ProviderKey", Assert.Throws<AiProblem>(() => cloud.Change("Claude", "https://api.anthropic.com/v1", true, null, removeKey: true, Now)).Code);
        // Switched off, a cloud provider may lose its key; an empty key on a later change keeps the stored one.
        var parked = AiProvider.Create("Gemini", ProviderKind.Gemini, "https://generativelanguage.googleapis.com/v1beta/openai", "cipher", Now);
        parked.Change("Gemini", parked.BaseUrl, false, null, removeKey: true, Now);
        Assert.False(parked.HasApiKey);
        parked.Change("Gemini", parked.BaseUrl, true, "new-cipher", false, Now);
        parked.Change("Gemini 2", parked.BaseUrl, true, "", false, Now);
        Assert.Equal("new-cipher", parked.ApiKeyCipher);
    }

    [Fact]
    public void No_model_may_be_opened_to_special_category_data_and_the_cost_counts_cached_input_at_its_own_price()
    {
        var caps = new ModelCapabilities(JsonSupport.Full, false, true, false);
        Assert.Equal("Ai.ModelD3", Assert.Throws<AiProblem>(() => AiModel.Create(Guid.NewGuid(), "M", "m", caps, ModelPrices.Free, [DataClass.D0, DataClass.D3], 4000, Now)).Code);
        Assert.Equal("Ai.ModelClasses", Assert.Throws<AiProblem>(() => AiModel.Create(Guid.NewGuid(), "M", "m", caps, ModelPrices.Free, [], 4000, Now)).Code);
        var prices = new ModelPrices(120m, 600m, 12m);
        // 1,000,000 input of which 400,000 cached, 100,000 output: 600k × 120 + 400k × 12 + 100k × 600, per million.
        Assert.Equal(72m + 4.8m + 60m, prices.Cost(1_000_000, 100_000, 400_000));
        var model = AiModel.Create(Guid.NewGuid(), "Claude", "claude-x", caps, prices, [DataClass.D1, DataClass.D0], 4000, Now);
        Assert.Equal("D0,D1", model.AllowedDataClasses);
        Assert.True(model.Allowed.Contains(DataClass.D1));
    }

    [Fact]
    public void A_use_key_is_dotted_lower_case_and_a_use_for_special_category_data_cannot_exist()
    {
        Assert.Equal("content.question-draft", AiUse.Create(" Content.Question-Draft ", "Soru taslağı", "Content", DataClass.D0, Now).Key);
        Assert.Equal("Ai.UseKey", Assert.Throws<AiProblem>(() => AiUse.Create("soru taslağı", "x", "content", DataClass.D0, Now)).Code);
        Assert.Equal("Ai.UseD3", Assert.Throws<AiProblem>(() => AiUse.Create("a.b", "x", "content", DataClass.D3, Now)).Code);
    }

    [Fact]
    public void The_panel_cannot_remove_a_path_the_owning_service_declared()
    {
        var use = AiUse.Create("content.question-draft", "Soru taslağı", "content", DataClass.D0, Now);
        use.DeclareContract(["questions", "questions[].stem"], Now);
        Assert.True(use.JsonOutput);
        Assert.Equal(new[] { "questions", "questions[].stem" }, use.RequiredPaths);

        // Adding is free; removing an owner path is refused; a contract without JSON output makes no sense.
        use.Configure(RouteMode.Api, [], 2000, 0.3, false, true, ["questions", "questions[].stem", "questions[].solution"], true, Now);
        Assert.Equal(3, use.RequiredPaths.Count);
        Assert.Equal("Ai.UseContractBroken", Assert.Throws<AiProblem>(() => use.Configure(RouteMode.Api, [], 2000, 0.3, false, true, ["questions"], true, Now)).Code);
        Assert.Equal("Ai.UseContract", Assert.Throws<AiProblem>(() => use.Configure(RouteMode.Api, [], 2000, 0.3, false, false, ["questions", "questions[].stem"], true, Now)).Code);
        Assert.Equal("Ai.UseContract", Assert.Throws<AiProblem>(() => use.DeclareContract(["sorular kökü"], Now)).Code);
    }

    [Fact]
    public void A_published_prompt_never_changes_and_only_a_retired_one_is_rolled_back()
    {
        var prompt = AiPromptVersion.Draft(Guid.NewGuid(), 1, "Sen bir soru yazarısın.", "{count} soru yaz.", "ilk", null, Now);
        prompt.Edit("Sen deneyimli bir soru yazarısın.", "{count} adet soru yaz.", null);
        prompt.Publish(null, Now);
        Assert.Equal("Ai.PromptNotDraft", Assert.Throws<AiProblem>(() => prompt.Edit("x", "y", null)).Code);
        Assert.Equal("Ai.PromptNotRetired", Assert.Throws<AiProblem>(() => prompt.Republish(null, Now)).Code);
        prompt.Retire();
        prompt.Republish(null, Now);
        Assert.Equal(PromptStatus.Published, prompt.Status);
        Assert.Equal("Ai.PromptEmpty", Assert.Throws<AiProblem>(() => AiPromptVersion.Draft(Guid.NewGuid(), 1, "", "  ", null, null, Now)).Code);
    }

    [Fact]
    public void A_template_fills_its_variables_keeps_doubled_braces_and_refuses_a_missing_variable()
    {
        const string template = "{count} adet {type} soru yaz. Biçim: {{\"questions\":[]}} Ders: {lesson}";
        Assert.Equal(new[] { "count", "type", "lesson" }, PromptTemplate.Variables(template));
        var text = PromptTemplate.Render(template, new Dictionary<string, string> { ["count"] = "3", ["type"] = "çoktan seçmeli", ["lesson"] = "Fizik {x}" });
        Assert.Equal("3 adet çoktan seçmeli soru yaz. Biçim: {\"questions\":[]} Ders: Fizik {x}", text);
        var problem = Assert.Throws<AiProblem>(() => PromptTemplate.Render(template, new Dictionary<string, string> { ["count"] = "3" }));
        Assert.Equal("Ai.PromptVariables", problem.Code);
        Assert.Contains("type, lesson", problem.Message);
    }

    [Fact]
    public void The_output_contract_finds_json_in_prose_and_names_what_is_missing()
    {
        Assert.True(JsonContract.TryExtract("İşte sorular:\n```json\n{\"questions\":[{\"stem\":\"a\",\"solution\":null},{\"stem\":\"b\"}]}\n```", out var document));
        using (document)
        {
            var root = document!.RootElement;
            Assert.Empty(JsonContract.Missing(root, ["questions", "questions[].stem"]));
            // null does not count as present; every element of the array must have the field.
            Assert.Equal(new[] { "questions[].solution", "meta.model" }, JsonContract.Missing(root, ["questions[].solution", "meta.model"]));
        }
        Assert.False(JsonContract.TryExtract("Üzgünüm, yazamadım.", out _));
        Assert.False(JsonContract.TryExtract("{ bozuk", out _));
        Assert.True(JsonContract.TryExtract("{\"questions\":[]}", out var empty));
        using (empty) Assert.Equal(new[] { "questions[].stem" }, JsonContract.Missing(empty!.RootElement, ["questions[].stem"]));
        Assert.True(JsonContract.IsValidPath("questions[].choices[]"));
        Assert.False(JsonContract.IsValidPath("questions[0].stem"));
        Assert.False(JsonContract.IsValidPath("soru kökü"));
    }
}

/// <summary>ADR-005 decisions 5–7: where a request may go.</summary>
public sealed class ModelRouterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Local = Guid.NewGuid(), LocalVision = Guid.NewGuid(), Claude = Guid.NewGuid(), Gemini = Guid.NewGuid();

    private static readonly IReadOnlyList<RouteCandidate> Candidates =
    [
        new(Local, ProviderHosting.SelfHosted, true, new HashSet<DataClass> { DataClass.D0, DataClass.D1, DataClass.D2 }, new ModelCapabilities(JsonSupport.Limited, true, true, false)),
        new(LocalVision, ProviderHosting.SelfHosted, true, new HashSet<DataClass> { DataClass.D0, DataClass.D1, DataClass.D2 }, new ModelCapabilities(JsonSupport.Limited, true, false, true)),
        new(Claude, ProviderHosting.Cloud, true, new HashSet<DataClass> { DataClass.D0, DataClass.D1, DataClass.D2 }, new ModelCapabilities(JsonSupport.Full, false, true, true)),
        new(Gemini, ProviderHosting.Cloud, true, new HashSet<DataClass> { DataClass.D0 }, new ModelCapabilities(JsonSupport.Limited, false, false, true))
    ];

    private static AiUse Use(DataClass dataClass, RouteMode mode = RouteMode.Auto, bool json = false, params Guid[] models)
    {
        var use = AiUse.Create("test.use", "Test", "tests", dataClass, Now);
        use.Configure(mode, models.Length == 0 ? [Claude, Local, LocalVision, Gemini] : models, 1000, 0.4, false, json, [], true, Now);
        return use;
    }

    private static RouteRequest Request(RouteMode mode, DataClass dataClass, bool vision = false, bool personalToCloud = false, bool budget = true, Guid? model = null) =>
        new(mode, model, dataClass, vision, personalToCloud, budget);

    [Fact]
    public void Content_without_personal_data_goes_anywhere_and_auto_tries_our_own_server_first()
    {
        var use = Use(DataClass.D0);
        Assert.Equal(new[] { Local, LocalVision, Claude, Gemini }, ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D0), Candidates));
        Assert.Equal(new[] { Claude, Gemini }, ModelRouter.Plan(use, Request(RouteMode.Api, DataClass.D0), Candidates));
        Assert.Equal(new[] { Local, LocalVision }, ModelRouter.Plan(use, Request(RouteMode.Local, DataClass.D0), Candidates));
    }

    [Fact]
    public void Student_text_stays_on_our_server_until_the_cloud_is_allowed_and_never_falls_back_to_a_cloud()
    {
        var use = Use(DataClass.D2);
        Assert.Equal(new[] { Local, LocalVision }, ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D2), Candidates));
        // Asking for the API does not open it.
        var held = Assert.Throws<AiProblem>(() => ModelRouter.Plan(use, Request(RouteMode.Api, DataClass.D2), Candidates));
        Assert.Equal("Ai.CloudNotAllowed", held.Code);
        Assert.Equal(403, held.Status);
        Assert.Equal("Ai.CloudNotAllowed", Assert.Throws<AiProblem>(() => ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D2, model: Claude), Candidates)).Code);
        // With the GPU server off there is no silent way out.
        var gpuDown = Candidates.Select(candidate => candidate.Hosting == ProviderHosting.SelfHosted ? candidate with { Active = false } : candidate).ToList();
        var problem = Assert.Throws<AiProblem>(() => ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D2), gpuDown));
        Assert.Equal("Ai.NoLocalModel", problem.Code);
        Assert.Equal(503, problem.Status);

        // Once allowed (legal package, institution setting, masking): the cloud models that accept D2 join; Gemini accepts only D0.
        Assert.Equal(new[] { Local, LocalVision, Claude }, ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D2, personalToCloud: true), Candidates));
        Assert.Equal(new[] { Claude }, ModelRouter.Plan(use, Request(RouteMode.Api, DataClass.D2, personalToCloud: true), Candidates));
    }

    [Fact]
    public void A_students_image_never_leaves_our_server_even_when_the_cloud_is_allowed()
    {
        var use = Use(DataClass.D2);
        Assert.Equal(new[] { LocalVision }, ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D2, vision: true, personalToCloud: true), Candidates));
        // A content image (D0) may go to a cloud model that reads images.
        Assert.Equal(new[] { LocalVision, Claude, Gemini }, ModelRouter.Plan(Use(DataClass.D0), Request(RouteMode.Auto, DataClass.D0, vision: true), Candidates));
    }

    [Fact]
    public void A_request_may_not_carry_more_than_its_use_allows_and_special_category_data_goes_nowhere()
    {
        var mismatch = Assert.Throws<AiProblem>(() => ModelRouter.Plan(Use(DataClass.D0), Request(RouteMode.Auto, DataClass.D2), Candidates));
        Assert.Equal("Ai.DataClassMismatch", mismatch.Code);
        Assert.Equal(403, mismatch.Status);
        Assert.Equal("Ai.DataClassD3", Assert.Throws<AiProblem>(() => ModelRouter.Plan(Use(DataClass.D2), Request(RouteMode.Local, DataClass.D3), Candidates)).Code);
    }

    [Fact]
    public void A_spent_budget_sends_auto_to_our_server_and_refuses_the_api()
    {
        var use = Use(DataClass.D0);
        Assert.Equal(new[] { Local, LocalVision }, ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D0, budget: false), Candidates));
        var problem = Assert.Throws<AiProblem>(() => ModelRouter.Plan(use, Request(RouteMode.Api, DataClass.D0, budget: false), Candidates));
        Assert.Equal("Ai.BudgetSpent", problem.Code);
        Assert.Equal(429, problem.Status);
        Assert.Equal("Ai.BudgetSpent", Assert.Throws<AiProblem>(() => ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D0, budget: false, model: Claude), Candidates)).Code);
    }

    [Fact]
    public void A_picked_model_must_be_in_the_list_and_json_needs_a_model_that_can_write_it()
    {
        var use = Use(DataClass.D0, RouteMode.Local, json: false, Claude, Local);
        // The person's pick wins over the use's default direction.
        Assert.Equal(new[] { Claude }, ModelRouter.Plan(use, Request(RouteMode.Local, DataClass.D0, model: Claude), Candidates));
        Assert.Equal("Ai.RouteModel", Assert.Throws<AiProblem>(() => ModelRouter.Plan(use, Request(RouteMode.Auto, DataClass.D0, model: Gemini), Candidates)).Code);

        var noJson = Candidates.Select(candidate => candidate.ModelId == Local ? candidate with { Capabilities = candidate.Capabilities with { Json = JsonSupport.None } } : candidate).ToList();
        Assert.Equal(new[] { Claude }, ModelRouter.Plan(Use(DataClass.D0, RouteMode.Auto, json: true, Local, Claude), Request(RouteMode.Auto, DataClass.D0), noJson));
        Assert.Equal("Ai.NoModel", Assert.Throws<AiProblem>(() => ModelRouter.Plan(Use(DataClass.D0, RouteMode.Auto, json: false, Local), Request(RouteMode.Api, DataClass.D0), Candidates)).Code);

        var off = Use(DataClass.D0);
        off.Configure(RouteMode.Auto, [Local], 1000, 0.4, false, false, [], isActive: false, Now);
        Assert.Equal("Ai.UseInactive", Assert.Throws<AiProblem>(() => ModelRouter.Plan(off, Request(RouteMode.Auto, DataClass.D0), Candidates)).Code);
    }
}
