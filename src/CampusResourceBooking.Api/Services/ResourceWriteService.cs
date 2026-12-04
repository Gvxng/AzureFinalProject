using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Services;

public sealed class ResourceWriteService(BookingDbContext database)
{
    public Task<ResourceWriteResult> CreateAsync(ResourceWriteRequest request, CancellationToken cancellationToken) =>
        SaveAsync(null, request, cancellationToken);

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

        return await SaveAsync(resource, request, cancellationToken);
    }

    private async Task<ResourceWriteResult> SaveAsync(
        Resource? resource, ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var category = await database.ResourceCategories.AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == request.CategoryId, cancellationToken);
        if (category is null)
        {
            return new(ResourceWriteStatus.InvalidCategory);
        }

        var name = request.Name!.Trim();
        var description = request.Description!.Trim();
        if (resource is null)
        {
            resource = new Resource { Name = name, CategoryId = category.Id, Description = description };
            database.Resources.Add(resource);
        }
        else
        {
            resource.Name = name;
            resource.CategoryId = category.Id;
            resource.Description = description;

            // A PUT replaces all editable fields together, even when some match the row we read.
            var entry = database.Entry(resource);
            entry.Property(item => item.Name).IsModified = true;
            entry.Property(item => item.CategoryId).IsModified = true;
            entry.Property(item => item.Description).IsModified = true;
        }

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
