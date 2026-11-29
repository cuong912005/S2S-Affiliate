using System.Reflection;
using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Contexts;
using S2S.Core.DataAccess.Repositories.Dictionaries;
using S2S.Core.Dictionary.Services;
using S2S.Core.Model.Dictionaries;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace Core.UnitTests;

public sealed class DictionaryScopeTests
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Id = Guid.NewGuid();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdvertiserCannotReadUpdateOrDeleteAnotherOwnersEntry(bool conversionType)
    {
        var user = User("Advertiser");
        var products = Stub<IProductRepository>((_, _) => Task.FromResult<ProductEntity?>(new() { Id = Id, AdvertiserId = Owner }));
        var types = Stub<IConversionTypeRepository>((_, _) => Task.FromResult<ConversionTypeEntity?>(new() { Id = Id, AdvertiserId = Owner }));
        var product = new ProductDictionary(products, null!, null!, user);
        var type = new ConversionTypeDictionary(types, null!, null!, user);
        Func<Task>[] actions = conversionType
            ? [async () => { await type.GetAsync(Id); }, () => type.UpdateAsync(Id, TypeUpdate()), () => type.DeleteAsync(Id, "old")]
            : [async () => { await product.GetAsync(Id); }, () => product.UpdateAsync(Id, ProductUpdate()), () => product.DeleteAsync(Id, "old")];
        foreach (var action in actions)
            Assert.Equal(404, (await Assert.ThrowsAsync<DomainException>(action)).StatusCode);
    }

    [Theory]
    [InlineData(false, "Advertiser")]
    [InlineData(true, "Advertiser")]
    [InlineData(false, "Admin")]
    [InlineData(true, "Admin")]
    public async Task SearchAddsOwnerConditionOnlyForAdvertiser(bool conversionType, string role)
    {
        QueryFilter? captured = null;
        var user = User(role);
        var filter = new QueryFilter { Conditions = [new("IsActive", FilterOperator.Equal, true)] };
        if (conversionType)
        {
            var repo = Stub<IConversionTypeRepository>((_, args) => {
                captured = (QueryFilter)args[0]!;
                return Task.FromResult(new PagedResult<ConversionTypeEntity>([], 1, 10, 0));
            });
            await new ConversionTypeDictionary(repo, null!, null!, user).GetPagedAsync(filter);
        }
        else
        {
            var repo = Stub<IProductRepository>((_, args) => {
                captured = (QueryFilter)args[0]!;
                return Task.FromResult(new PagedResult<ProductEntity>([], 1, 10, 0));
            });
            await new ProductDictionary(repo, null!, null!, user).GetPagedAsync(filter);
        }
        Assert.NotNull(captured);
        Assert.Contains(filter.Conditions[0], captured.Conditions);
        var owners = captured.Conditions.Where(c => c.Field == "AdvertiserId").ToArray();
        if (role == "Admin") Assert.Empty(owners);
        else Assert.Equal(Actor, Assert.Single(owners).Value);
    }

    // Admin sửa danh mục của đối tác phải so mã trong danh mục của đối tác đó.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdminDuplicateCheckUsesExistingOwner(bool conversionType)
    {
        Guid? checkedOwner = null;
        var user = User("Admin");
        DomainException error;
        if (conversionType)
        {
            var repo = Stub<IConversionTypeRepository>((method, args) => {
                if (method == "GetByIdAsync") return Task.FromResult<ConversionTypeEntity?>(new() { Id = Id, AdvertiserId = Owner });
                checkedOwner = (Guid)args[0]!;
                return Task.FromResult<ConversionTypeEntity?>(new() { Id = Guid.NewGuid(), AdvertiserId = Owner });
            });
            error = await Assert.ThrowsAsync<DomainException>(() => new ConversionTypeDictionary(repo, null!, null!, user).UpdateAsync(Id, TypeUpdate()));
        }
        else
        {
            var repo = Stub<IProductRepository>((method, args) => {
                if (method == "GetByIdAsync") return Task.FromResult<ProductEntity?>(new() { Id = Id, AdvertiserId = Owner });
                checkedOwner = (Guid)args[0]!;
                return Task.FromResult<ProductEntity?>(new() { Id = Guid.NewGuid(), AdvertiserId = Owner });
            });
            error = await Assert.ThrowsAsync<DomainException>(() => new ProductDictionary(repo, null!, null!, user).UpdateAsync(Id, ProductUpdate()));
        }
        Assert.Equal(Owner, checkedOwner);
        Assert.Equal(conversionType ? "conversion_type_code_exists" : "product_sku_exists", error.Code);
        Assert.Equal(409, error.StatusCode);
    }

    private static UpdateProductRequest ProductUpdate() => new("sku", "Product", null, null, 10, "VND", null, null, true) { RowVersion = "old" };
    private static UpdateConversionTypeRequest TypeUpdate() => new("purchase", "Purchase", null, "Sales", 30, null, null, true) { RowVersion = "old" };
    private static IUserContext User(string role) => Stub<IUserContext>((method, _) => method switch {
        "get_UserId" => Actor,
        "get_Role" => role,
        _ => throw new NotSupportedException(method),
    });
    public class InterfaceStub : DispatchProxy
    {
        public Func<string, object?[], object?> Call { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Call(method!.Name, args ?? []);
    }
    private static T Stub<T>(Func<string, object?[], object?> call) where T : class
    {
        var value = DispatchProxy.Create<T, InterfaceStub>();
        ((InterfaceStub)(object)value).Call = call;
        return value;
    }
}
