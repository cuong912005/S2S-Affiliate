using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Dictionaries;

namespace S2S.Core.Dictionary.Interfaces;

// Loại chuyển đổi dùng cùng hợp đồng CRUD có phiên bản để cập nhật an toàn như dữ liệu nghiệp vụ.
public interface IConversionTypeDictionary
    : IBaseBusiness<ConversionTypeEntity, Guid, CreateConversionTypeRequest, UpdateConversionTypeRequest, ConversionTypeView>;
