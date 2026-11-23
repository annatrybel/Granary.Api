using System.Net;
using System.Text.Json;
using Granary.Api.IntegrationTests.Base;
using Granary.Api.IntegrationTests.Fixtures;
using Granary.Api.IntegrationTests.Utils;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.IntegrationTests.Tests.Endpoints.User.Profile;

public sealed class UpdateProfileTests(GranaryApiFactory factory) : IntegrationTestBase(factory)
{
    /// <summary>
    /// Aktualizacja nazwy i awatara bez pola DietId zachowuje dotychczasową dietę oraz zapisuje plik w folderze avatars.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_ValidMultipartPreservingDiet_Return200()
    {
        // Arrange
        var veganDietId = await Data.GetDietIdAsync("vegan");
        var (client, user) = await CreateUserClientAsync(dietId: veganDietId);
        var newUsername = $"chef_{Guid.NewGuid():N}"[..16];
        using var form = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "avatar.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("username", newUsername));

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(newUsername, json.RootElement.GetProperty("username").GetString());
        var avatarUrl = json.RootElement.GetProperty("avatarUrl").GetString();
        Assert.False(string.IsNullOrWhiteSpace(avatarUrl));
        Assert.Single(Factory.FileStorage.UploadedObjects, o => o.StoragePath.StartsWith("avatars/", StringComparison.Ordinal));

        var savedDietId = await Persistence.QueryAsync(db =>
            db.Users.Where(u => u.Id == user.Id).Select(u => u.DietId).SingleAsync());
        Assert.Equal(veganDietId, savedDietId);
    }

    /// <summary>
    /// Zajęta nazwa użytkownika zostaje odrzucona z kodem 400 Profile.UsernameUpdateFailed jeszcze przed wysłaniem pliku awatara do storage.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_DuplicateUsernameWithAvatar_Return400()
    {
        // Arrange
        var (_, existingUser) = await CreateUserClientAsync();
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "wasted.png",
            TestMediaBytes.TinyPng,
            "image/png",
            ("username", existingUser.UserName!));

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.UsernameUpdateFailed");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Przesłanie pustego pliku (0 bajtów) jako awatara zwraca 400 Profile.AvatarEmpty.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_ZeroByteAvatar_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "empty.png",
            []);

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.AvatarEmpty");
    }

    /// <summary>
    /// Nieznany identyfikator diety przekazany w formularzu zwraca 404 Diet.NotFound.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_UnknownDietId_Return404()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateFieldsOnly(("dietId", Guid.NewGuid().ToString()));

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.NotFound,
            "Diet.NotFound");
    }

    /// <summary>
    /// Anonimowe wywołanie aktualizacji profilu zwraca 401 Auth.Unauthorized.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_AnonymousRequest_Return401()
    {
        // Arrange
        using var client = CreateAnonymousClient();
        using var form = MultipartContentUtils.CreateFieldsOnly(("username", "anon"));

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.Unauthorized,
            "Auth.Unauthorized");
    }

    /// <summary>
    /// Przesłanie pliku SVG lub HTML zamaskowanego nagłówkiem image/png zostaje odrzucone kodem 400 Profile.InvalidAvatarType bez zapisu w storage.
    /// </summary>
    [Theory]
    [InlineData("avatar.svg", "image/png", true)]
    [InlineData("avatar.html", "image/jpeg", false)]
    public async Task UpdateProfile_NonRasterAvatarBytes_Return400(string fileName, string contentType, bool useSvg)
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        var bytes = useSvg ? TestMediaBytes.SvgPayload : TestMediaBytes.HtmlPayload;
        using var form = MultipartContentUtils.CreateImageUpload("avatar", fileName, bytes, contentType);

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.InvalidAvatarType");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Awatar przekraczający limit 5 MB zostaje odrzucony kodem 400 Profile.AvatarTooLarge przed wywołaniem storage.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_OversizedAvatar_Return400()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "huge.png",
            TestMediaBytes.CreateOversizedPng(),
            "image/png");

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        using var _ = await ProblemDetailsAssert.ReadAndAssertAsync(
            response,
            HttpStatusCode.BadRequest,
            "Profile.AvatarTooLarge");
        Assert.Empty(Factory.FileStorage.UploadedObjects);
    }

    /// <summary>
    /// Prawidłowe bajty PNG przesłane z mylącym rozszerzeniem .svg zapisują obiekt w storage pod bezpiecznym rozszerzeniem .png.
    /// </summary>
    [Fact]
    public async Task UpdateProfile_MisleadingFilenameExtension_Return200()
    {
        // Arrange
        var (client, _) = await CreateUserClientAsync();
        using var form = MultipartContentUtils.CreateImageUpload(
            "avatar",
            "exploit.svg",
            TestMediaBytes.TinyPng,
            "image/svg+xml");

        // Act
        using var response = await client.PutAsync("/api/profile/update-profile", form);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var uploaded = Assert.Single(Factory.FileStorage.UploadedObjects);
        Assert.EndsWith(".png", uploaded.StoragePath, StringComparison.Ordinal);
        Assert.Equal("image/png", uploaded.ContentType);
    }
}
