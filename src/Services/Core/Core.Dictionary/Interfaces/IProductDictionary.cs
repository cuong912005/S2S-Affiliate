using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Dictionaries;

namespace S2S.Core.Dictionary.Interfaces;

public interface IProductDictionary
    : IBaseBusiness<ProductEntity, Guid, CreateProductRequest, UpdateProductRequest, ProductView>;
