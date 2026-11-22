using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Dictionaries;

namespace S2S.Core.Dictionary.Interfaces;

// Danh mục sản phẩm đi qua nghiệp vụ để áp quyền sở hữu thay vì truy cập trực tiếp repository.
public interface IProductDictionary
    : IBaseBusiness<ProductEntity, Guid, CreateProductRequest, UpdateProductRequest, ProductView>;
