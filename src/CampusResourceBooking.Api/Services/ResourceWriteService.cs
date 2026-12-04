using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Services;

public sealed class ResourceWriteService(BookingDbContext database)
{
    public async Task<ResourceWriteResult> CreateAsync(ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var category = await FindCategoryAsync(request.CategoryId, cancellationToken);
        if (category is null)
        {
            return new(ResourceWriteStatus.InvalidCategory);
        }

        var resource = new Resource { Name = request.Name!.Trim() };
        database.Resources.Add(resource);
        return await SaveAsync(resource, category, request.Description!, cancellationToken);
    }

    public async Task<ResourceWriteResult> UpdateAsync(
        int id, ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var resource = await database.Resources.FindAsync([id], cancellationToken);
        if (resource is null)
        {
            return new(ResourceWriteStatus.NotFound);
        }

        if (resource.IsRetired)
        {
            return new(ResourceWriteStatus.Retired);
        }

        var category = await FindCategoryAsync(request.CategoryId, cancellationToken);
        if (category is null)
        {
            return new(ResourceWriteStatus.InvalidCategory);
        }

        resource.Name = request.Name!.Trim();
        return await SaveAsync(resource, category, request.Description!, cancellationToken);
    }

    private Task<ResourceCategory?> FindCategoryAsync(int id, CancellationToken cancellationToken) =>
        database.ResourceCategories.AsNoTracking().FirstOrDefaultAsync(category => category.Id == id, cancellationToken);

    private async Task<ResourceWriteResult> SaveAsync(
        Resource resource, ResourceCategory category, string description, CancellationToken cancellationToken)
    {
        resource.CategoryId = category.Id;
        resource.Description = description.Trim();
        await database.SaveChangesAsync(cancellationToken);
        return new(ResourceWriteStatus.Saved,
            new ResourceDetail(resource.Id, resource.Name, new CategoryResponse(category.Id, category.Name), resource.Description));
    }
}

public enum ResourceWriteStatus
{
    Saved,
    InvalidCategory,
    NotFound,
    Retired
}

public sealed record ResourceWriteResult(ResourceWriteStatus Status, ResourceDetail? Resource = null);
