namespace Granary.Api.Models.Dto.Catalog
{
    public class AdminCategoriesQueryDto : PagedQueryDto
    {
        public AdminCategoriesQueryDto()
        {
            PageSize = 20;
        }
    }
}
