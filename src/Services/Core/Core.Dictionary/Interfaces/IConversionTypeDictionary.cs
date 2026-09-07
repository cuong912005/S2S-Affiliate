using S2S.Contracts.Dictionaries;
using S2S.Core.Business.Interfaces;
using S2S.Core.Model.Dictionaries;

namespace S2S.Core.Dictionary.Interfaces;

public interface IConversionTypeDictionary
    : IBaseBusiness<ConversionTypeEntity, Guid, CreateConversionTypeRequest, UpdateConversionTypeRequest, ConversionTypeView>;
