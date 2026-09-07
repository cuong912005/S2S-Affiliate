using S2S.Core.DataAccess.Mapping;
using S2S.Core.DataAccess.Query;
using S2S.Core.Model.Campaigns;
using S2S.Core.Model.Conversions;
using S2S.Core.Model.Dictionaries;
using S2S.SharedKernel.Filtering;

namespace Core.UnitTests;

public sealed class ReadViewMappingTests
{
    [Fact]
    public void DictionaryEntity_UsesViewForReadsAndTableForWrites()
    {
        var map = EntityMap.Create<ProductEntity>();

        Assert.Equal("products", map.TableName);
        Assert.Equal("vw_dictionary_products", map.ReadSourceName);
        Assert.StartsWith("select * from vw_dictionary_products", new SqlQueryBuilder(map).BuildSelect(new QueryFilter()).Sql);
    }

    [Theory]
    [InlineData(typeof(ConversionTypeEntity), "conversion_types", "vw_dictionary_conversion_types")]
    [InlineData(typeof(CampaignEntity), "campaigns", "vw_core_campaigns")]
    [InlineData(typeof(ConversionEntity), "conversions", "vw_core_conversions")]
    [InlineData(typeof(ConversionItemEntity), "conversion_items", "vw_core_conversion_items")]
    public void CoreEntity_SeparatesWriteTableFromReadView(Type entityType, string tableName, string viewName)
    {
        var create = typeof(EntityMap).GetMethod(nameof(EntityMap.Create))!.MakeGenericMethod(entityType);
        var map = Assert.IsType<EntityMap>(create.Invoke(null, null));

        Assert.Equal(tableName, map.TableName);
        Assert.Equal(viewName, map.ReadSourceName);
    }
}
