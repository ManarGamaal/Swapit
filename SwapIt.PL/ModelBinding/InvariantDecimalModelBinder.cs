using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Globalization;
using System.Threading.Tasks;

namespace SwapIt.PL.ModelBinding
{
    public sealed class InvariantDecimalModelBinder : IModelBinder
    {
        public Task BindModelAsync(ModelBindingContext bindingContext)
        {
            var valueResult = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
            if (valueResult == ValueProviderResult.None)
            {
                return Task.CompletedTask;
            }

            bindingContext.ModelState.SetModelValue(bindingContext.ModelName, valueResult);
            var rawValue = valueResult.FirstValue;
            var nullableUnderlyingType = System.Nullable.GetUnderlyingType(bindingContext.ModelMetadata.ModelType);

            if (string.IsNullOrWhiteSpace(rawValue))
            {
                bindingContext.Result = ModelBindingResult.Success(
                    nullableUnderlyingType == null ? 0m : null);
                return Task.CompletedTask;
            }

            const NumberStyles styles = NumberStyles.AllowLeadingWhite |
                                        NumberStyles.AllowTrailingWhite |
                                        NumberStyles.AllowLeadingSign |
                                        NumberStyles.AllowDecimalPoint;

            if (decimal.TryParse(rawValue, styles, CultureInfo.InvariantCulture, out var value))
            {
                bindingContext.Result = ModelBindingResult.Success(value);
                return Task.CompletedTask;
            }

            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                "Enter a valid number using a period as the decimal separator.");
            return Task.CompletedTask;
        }
    }
}
