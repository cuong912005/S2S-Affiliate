using Microsoft.Extensions.DependencyInjection;
using S2S.Core.DataAccess.DependencyInjection;
using S2S.Core.Dictionary.Interfaces;
using S2S.Core.Dictionary.Services;

namespace S2S.Core.Dictionary.DependencyInjection;

public static class DictionaryServiceCollectionExtensions
{
    public static IServiceCollection AddCoreDictionary(this IServiceCollection services)
    {
        services.AddCoreDataAccess();
        services.AddScoped<IProductDictionary, ProductDictionary>();
        services.AddScoped<IConversionTypeDictionary, ConversionTypeDictionary>();
        return services;
    }
}
