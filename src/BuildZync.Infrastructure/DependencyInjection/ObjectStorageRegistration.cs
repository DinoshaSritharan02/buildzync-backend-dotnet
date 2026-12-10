using BuildZync.Application.Abstractions;
using BuildZync.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Infrastructure.DependencyInjection;

public static class ObjectStorageRegistration
{
    public static IServiceCollection AddBuildZyncObjectStorage(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(CloudflareR2Options.SectionName);
        var r2 = new CloudflareR2Options
        {
            Enabled = bool.TryParse(section["Enabled"], out var enabled) ? enabled : null,
            AccountId = section["AccountId"] ?? string.Empty,
            BucketName = section["BucketName"] ?? string.Empty,
            Endpoint = section["Endpoint"] ?? string.Empty,
            AccessKeyId = section["AccessKeyId"] ?? string.Empty,
            SecretAccessKey = section["SecretAccessKey"] ?? string.Empty,
            Region = string.IsNullOrWhiteSpace(section["Region"]) ? "auto" : section["Region"]!,
            PresignUploadExpirySeconds = int.TryParse(section["PresignUploadExpirySeconds"], out var upExp) && upExp > 0 ? upExp : 600,
            PresignDownloadExpirySeconds = int.TryParse(section["PresignDownloadExpirySeconds"], out var dlExp) && dlExp > 0 ? dlExp : 300,
            MaxPdfSizeBytes = long.TryParse(section["MaxPdfSizeBytes"], out var maxPdf) && maxPdf > 0 ? maxPdf : 25L * 1024L * 1024L,
            MaxImageSizeBytes = long.TryParse(section["MaxImageSizeBytes"], out var maxImg) && maxImg > 0 ? maxImg : 10L * 1024L * 1024L
        };

        services.AddSingleton(r2);
        services.AddSingleton<IObjectStorageService>(_ =>
            r2.IsConfigured
                ? new CloudflareR2ObjectStorageService(r2)
                : new LocalDevObjectStorageService(r2));

        return services;
    }
}
