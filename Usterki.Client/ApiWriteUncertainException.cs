using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Client;

public sealed class ApiWriteUncertainException : Exception
{
    public ApiWriteUncertainException(Exception innerException)
        : base(
            "Nie udało się potwierdzić zapisu. " +
            "Operacja mogła zostać wykonana. " +
            "Sprawdź dane przed ponowną próbą.",
            innerException)
    {
    }
}