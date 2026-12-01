using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.CatalogProducts;

public sealed class RecognizeProductImageTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Skanowanie zdjęcia produktu zwraca rozpoznane dane z Groq Vision bez zapisu pliku w object storage na etapie podglądu.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_ValidImage_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        Factory.GroqClient.EnqueueVisionJson(
            """{"name":"Awokado Hass","categoryName":"Owoce i Warzywa","suggestedLocation":"Fridge","estimatedExpiryDays":5,"defaultUnit":"szt."}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "avocado.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Awokado Hass", dto.GetProperty("name").GetString());
        Assert.Equal("Fridge", dto.GetProperty("suggestedLocation").GetString());
        Assert.Equal(5, dto.GetProperty("estimatedExpiryDays").GetInt32());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("matchedProductId").ValueKind);
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Gdy rozpoznany produkt odpowiada pozycji z globalnego katalogu (dokładnie lub zbliżoną nazwą trigramową), zwracany jest matchedProductId oraz categoryId z katalogu.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_MatchesGlobalCatalogProduct_ReturnsMatchedProductId()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var uniqueBase = $"Karambola{Guid.NewGuid():N}"[..16];
        var globalProduct = await Data.CreateProductAsync(
            categoryId,
            name: uniqueBase,
            unit: "g",
            defaultShelfLifeDays: 10);

        Factory.GroqClient.EnqueueVisionJson(
            $$"""{"name":"{{uniqueBase}} świeża","categoryName":"Inne","suggestedLocation":"Lodówka","estimatedExpiryDays":4,"defaultUnit":"szt."}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "fruit.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(globalProduct.Id, dto.GetProperty("matchedProductId").GetGuid());
        Assert.Equal(categoryId, dto.GetProperty("categoryId").GetGuid());
        Assert.Equal(uniqueBase, dto.GetProperty("name").GetString());
        Assert.Equal("g", dto.GetProperty("defaultUnit").GetString());
        Assert.Equal(10, dto.GetProperty("estimatedExpiryDays").GetInt32());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("imageUrl").ValueKind);
    }

    /// <summary>
    /// Nieznany produkt poza globalnym katalogiem zwraca matchedProductId=null oraz dopasowane categoryId na podstawie kategorii zasugerowanej przez AI.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_UnknownProduct_ResolvesSuggestedCategoryId()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var dairyCategoryId = await Persistence.QueryAsync(db =>
            db.Categories.Where(c => c.Name == "Nabiał i Jaja").Select(c => c.Id).FirstAsync());
        var rareName = $"EgzotycznySer_{Guid.NewGuid():N}"[..22];

        Factory.GroqClient.EnqueueVisionJson(
            $$"""{"name":"{{rareName}}","categoryName":"Nabiał","suggestedLocation":"Lodówka","estimatedExpiryDays":6,"defaultUnit":"op."}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "cheese.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("matchedProductId").ValueKind);
        Assert.Equal(dairyCategoryId, dto.GetProperty("categoryId").GetGuid());
        Assert.Equal("Nabiał i Jaja", dto.GetProperty("categoryName").GetString());
        Assert.Equal(rareName, dto.GetProperty("name").GetString());
        Assert.Equal("Fridge", dto.GetProperty("suggestedLocation").GetString());
        Assert.Equal("pkg", dto.GetProperty("defaultUnit").GetString());
    }

    /// <summary>
    /// Rozpoznanie produktu z nagłówkiem Accept-Language: en zwraca zlokalizowane nazwy produktu/kategorii oraz kanoniczne kody lokalizacji i jednostki.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_EnglishAcceptLanguage_LocalizesResultAndCanonicalizesEnums()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var dairyCategoryId = await Persistence.QueryAsync(db =>
            db.Categories.Where(c => c.Name == "Nabiał i Jaja").Select(c => c.Id).FirstAsync());
        var enLangId = await Data.GetLanguageIdAsync("en");
        var uniqueBase = $"SerKozi{Guid.NewGuid():N}"[..16];
        var globalProduct = await Data.CreateProductAsync(
            dairyCategoryId,
            name: uniqueBase,
            unit: "szt.",
            defaultShelfLifeDays: 12);
        await Data.AddProductTranslationAsync(globalProduct.Id, enLangId, $"{uniqueBase} Goat Cheese");

        Factory.GroqClient.EnqueueVisionJson(
            $$"""{"name":"{{uniqueBase}} Goat Cheese","categoryName":"Dairy & Eggs","suggestedLocation":"Zamrażarka","estimatedExpiryDays":5,"defaultUnit":"op."}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "goat-cheese.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/catalog-products/recognize-image")
        {
            Content = form
        };
        request.Headers.AcceptLanguage.ParseAdd("en");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(globalProduct.Id, dto.GetProperty("matchedProductId").GetGuid());
        Assert.Equal($"{uniqueBase} Goat Cheese", dto.GetProperty("name").GetString());
        Assert.Equal("Dairy & Eggs", dto.GetProperty("categoryName").GetString());
        Assert.Equal("Freezer", dto.GetProperty("suggestedLocation").GetString());
        Assert.Equal("pcs", dto.GetProperty("defaultUnit").GetString());
    }

    /// <summary>
    /// Fuzzy dopasowanie dla języka angielskiego rankinguje kandydatów po najlepszym podobieństwie (łącznie z tłumaczeniami), a nie wyłącznie po polskiej nazwie.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_EnglishFuzzyMatch_RanksByTranslationSimilarity()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var categoryId = await Data.GetCategoryIdAsync();
        var enLangId = await Data.GetLanguageIdAsync("en");
        var suffix = Guid.NewGuid().ToString("N")[..8];

        // Polish name happens to look closer to the query prefix, but English translation is weaker
        var weakerEn = await Data.CreateProductAsync(categoryId, name: $"Cheddar{suffix}xyz", unit: "g");
        await Data.AddProductTranslationAsync(weakerEn.Id, enLangId, $"Cheddar{suffix} Aged Block");

        // Polish name is completely unrelated, while English translation is a near-exact fuzzy match
        var strongerEn = await Data.CreateProductAsync(categoryId, name: $"ZupelnieInnaNazwa{suffix}", unit: "g");
        await Data.AddProductTranslationAsync(strongerEn.Id, enLangId, $"Cheddar{suffix} Cheese");

        Factory.GroqClient.EnqueueVisionJson(
            $$"""{"name":"Cheddar{{suffix}} Cheeses","categoryName":"Dairy & Eggs","suggestedLocation":"Fridge","estimatedExpiryDays":14,"defaultUnit":"g"}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "cheddar.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/catalog-products/recognize-image")
        {
            Content = form
        };
        request.Headers.AcceptLanguage.ParseAdd("en");

        // Act
        using var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(strongerEn.Id, dto.GetProperty("matchedProductId").GetGuid());
        Assert.Equal($"Cheddar{suffix} Cheese", dto.GetProperty("name").GetString());
    }

    /// <summary>
    /// Nierozpoznana kategoria z LLM nie przecieka po angielsku do polskich użytkowników, a nieznana jednostka spada do kanonicznego kodu pcs.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_UnmatchedCategoryAndUnknownUnit_FallBackToLocalizedCategoryAndCanonicalUnit()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var rareName = $"EgzotycznyProdukt_{Guid.NewGuid():N}"[..24];

        Factory.GroqClient.EnqueueVisionJson(
            $$"""{"name":"{{rareName}}","categoryName":"Unmatched English Category","suggestedLocation":"Fridge","estimatedExpiryDays":5,"defaultUnit":"bottle"}""");
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "mystery.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = JsonElement.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("matchedProductId").ValueKind);
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("categoryId").ValueKind);
        Assert.Equal("Inne", dto.GetProperty("categoryName").GetString());
        Assert.Equal("pcs", dto.GetProperty("defaultUnit").GetString());
    }

    /// <summary>
    /// Brak pliku image lub przesłanie pustego pliku (0 bajtów) zwraca 400 Vision.ImageRequired.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_MissingOrEmptyImage_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateFieldsOnly(("noop", "ignored"));

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Vision.ImageRequired");
    }

    /// <summary>
    /// Anonimowe wywołanie rozpoznawania produktu ze zdjęcia zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "avocado.jpg",
            TestMediaBytes.TinyJpeg,
            "image/jpeg");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Przesłanie pliku SVG zamaskowanego nagłówkiem image/png zostaje odrzucone kodem 400 Vision.InvalidImageType bez wywołania Groq AI.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_NonRasterPayload_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "fake.png",
            TestMediaBytes.SvgPayload,
            "image/png");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Vision.InvalidImageType");
        Assert.Empty(Factory.GroqClient.RecordedVisionRequests);
    }

    /// <summary>
    /// Zdjęcie przekraczające 5 MB zostaje odrzucone kodem 400 Vision.ImageTooLarge przed komunikacją z modelem AI.
    /// </summary>
    [Fact]
    public async Task RecognizeProductImage_OversizedImage_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "image",
            "huge.png",
            TestMediaBytes.CreateOversizedPng(),
            "image/png");

        // Act
        using var response = await client.PostAsync("/api/catalog-products/recognize-image", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Vision.ImageTooLarge");
        Assert.Empty(Factory.GroqClient.RecordedVisionRequests);
    }
}
