using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Granary.Api.Extensions;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fakes;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Granary.Api.Services.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Granary.Api.IntegrationTests.Tests.E2e;

public sealed class AiPreviewMediaSafetyE2eTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    private const string SecretPollinationsKey = "SECRET_POLLINATIONS_KEY_WORKFLOW";

    /// <summary>
    /// Podglądy AI (zdjęcia produktów, przepisów i skanowanie paragonu/obrazu) nie zapisują nic w object storage ani nie ujawniają kluczy API, a zapis następuje dopiero przy zatwierdzeniu encji.
    /// </summary>
    [Fact]
    public async Task AiPreviewToSave_LeavesStorageCleanOnPreviewAndPersistsOnlyOnConfirm()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueChatJson("""{"isValid":true,"prompt":"gourmet tomato soup bowl"}""");
        Factory.GroqClient.EnqueueChatJson("""{"isValid":true,"prompt":"fresh red apple studio shot"}""");
        Factory.GroqClient.EnqueueVisionJson("""{"name":"Kiwi","categoryName":"Owoce i Warzywa","suggestedLocation":"Fridge","estimatedExpiryDays":7,"defaultUnit":"szt."}""");

        // Act — 3 previews (zero storage writes)
        using var recipeImgResp = await client.PostAsJsonAsync("/api/recipes/generate-image", new { title = "Zupa pomidorowa" });
        Assert.Equal(HttpStatusCode.OK, recipeImgResp.StatusCode);
        var recipeDataUri = JsonElement.Parse(await recipeImgResp.Content.ReadAsStringAsync()).GetProperty("imageUrl").GetString()!;

        using var productImgResp = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new { name = "Jabłko" });
        Assert.Equal(HttpStatusCode.OK, productImgResp.StatusCode);
        var productDataUri = await productImgResp.Content.ReadFromJsonAsync<string>();

        using var scanForm = MultipartContentUtils.CreateImageUpload("image", "kiwi.jpg", TestMediaBytes.TinyJpeg, "image/jpeg");
        using var visionResp = await client.PostAsync("/api/catalog-products/recognize-image", scanForm);
        Assert.Equal(HttpStatusCode.OK, visionResp.StatusCode);

        Assert.Empty(Factory.FileStorage.UploadedObjects);

        // Confirm save -> persists into recipes/ and products/
        using var createRecipeResp = await client.PostAsJsonAsync("/api/recipes", new
        {
            title = $"ZupaSafe_{Guid.NewGuid():N}"[..16],
            imageUrl = recipeDataUri,
            steps = new[] { "Gotuj" },
            prepTimeMinutes = 15,
            servings = 2,
            ingredients = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.OK, createRecipeResp.StatusCode);

        using var addPantryResp = await client.PostAsJsonAsync("/api/pantry/items", new
        {
            customProductName = $"JabłkoSafe_{Guid.NewGuid():N}"[..18],
            customImageUrl = productDataUri,
            quantity = 2m,
            location = "Fridge",
            expirationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });
        Assert.Equal(HttpStatusCode.OK, addPantryResp.StatusCode);

        // Assert
        Assert.Equal(2, Factory.FileStorage.UploadedObjects.Count);
        Assert.Contains(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("recipes/", StringComparison.Ordinal));
        Assert.Contains(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("products/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Awaria zewnętrznego dostawcy Pollinations (429/HTML) lub Storage (502) zwraca ProblemDetails 502 bez zapisu sierot w bazie i bez wycieku klucza POLLINATIONS_API_KEY.
    /// </summary>
    [Fact]
    public async Task AiPreviewAndStorageOutage_Returns502WithoutLeakingKeysOrCreatingOrphans()
    {
        // Arrange
        Uri? capturedUri = null;
        var nextStatus = HttpStatusCode.TooManyRequests;
        Func<HttpContent> nextContent = () => new StringContent("rate limited");

        await using var customFactory = Factory.WithSettings(
            new Dictionary<string, string?>
            {
                ["GROQ_API_KEY"] = "test-groq-key",
                ["POLLINATIONS_API_KEY"] = SecretPollinationsKey
            },
            services =>
            {
                services.RemoveAll<IPollinationsImageClient>();
                services.AddPollinationsHttpClient()
                    .ConfigurePrimaryHttpMessageHandler(() => new StubHttpMessageHandler(req =>
                    {
                        capturedUri = req.RequestUri;
                        return Task.FromResult(new HttpResponseMessage(nextStatus)
                        {
                            Content = nextContent()
                        });
                    }));
            });

        var groq = customFactory.Services.GetRequiredService<FakeGroqClient>();
        var (_, user) = await CreateUserClientAsync();
        using var client = CreateClientForUser(user, "User", customFactory);

        // Act & Assert — 429 outage
        groq.EnqueueChatJson("""{"isValid":true,"prompt":"ripe pear"}""");
        using var outageResp = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new { name = "Gruszka" });
        using var outageProblem = await ProblemDetailsAssert.ReadAndAssertAsync(outageResp, HttpStatusCode.BadGateway, "AiImage.ProviderFailed");
        Assert.DoesNotContain(SecretPollinationsKey, outageProblem.RootElement.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(capturedUri);
        Assert.Contains($"key={SecretPollinationsKey}", capturedUri!.Query, StringComparison.Ordinal);

        // HTML challenge page disguised as 200 OK
        nextStatus = HttpStatusCode.OK;
        nextContent = () => new StringContent("<html>challenge</html>", Encoding.UTF8, "text/html");
        groq.EnqueueChatJson("""{"isValid":true,"prompt":"ripe pear"}""");
        using var htmlResp = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new { name = "Gruszka" });
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(htmlResp, HttpStatusCode.BadGateway, "AiImage.ProviderFailed");

        // Malformed LLM JSON -> 502 Ai.InvalidResponse
        groq.EnqueueChatJson("not valid json");
        using var malformedResp = await client.PostAsJsonAsync("/api/pantry/items/generate-product-image", new { name = "Gruszka" });
        using var __ = await ProblemDetailsAssert.ReadAndAssertAsync(malformedResp, HttpStatusCode.BadGateway, "Ai.InvalidResponse");

        // Storage upload failure -> 502 Storage.UploadFailed without corrupting category
        var category = await Data.CreateCategoryAsync(name: "SafeCat");
        Factory.FileStorage.FailNextUpload = true;
        var (adminClient, _) = await CreateAdminClientAsync();
        using var uploadForm = MultipartContentUtils.CreateImageUpload("ImageFile", "fail.png", TestMediaBytes.TinyPng, "image/png", ("Name", "SafeCat"), ("DisplayOrder", "1"));
        using var storageFailResp = await adminClient.PutAsync($"/api/admin/categories/{category.Id}", uploadForm);
        using var ___ = await ProblemDetailsAssert.ReadAndAssertAsync(storageFailResp, HttpStatusCode.BadGateway, "Storage.UploadFailed");
        Assert.Empty(Factory.FileStorage.UploadedObjects);

        // Email failure on admin CreateUser -> 502 Email.SendFailed + DB rollback
        var adminRoleId = await Data.GetRoleIdAsync("User");
        Factory.EmailSender.SetFailure((_, _, _) => new InvalidOperationException("SMTP down"));
        var rolledBackEmail = $"rb-{Guid.NewGuid():N}@granary.test";
        using var emailFailResp = await adminClient.PostAsJsonAsync("/api/adminPanel/users/create-user", new
        {
            email = rolledBackEmail,
            userName = $"rb_{Guid.NewGuid():N}"[..12],
            roleId = adminRoleId.ToString()
        });
        using var ____ = await ProblemDetailsAssert.ReadAndAssertAsync(emailFailResp, HttpStatusCode.BadGateway, "Email.SendFailed");
        Assert.False(await Persistence.QueryAsync(db => db.Users.AnyAsync(u => u.Email == rolledBackEmail)));
    }
}
