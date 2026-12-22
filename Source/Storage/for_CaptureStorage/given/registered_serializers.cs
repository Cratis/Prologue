// Copyright (c) Cratis. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if DEBUG
namespace Cratis.Prologue.Storage.for_CaptureStorage.given;

public class registered_serializers : Specification
{
    static readonly Lock _registration = new();

    void Establish()
    {
        // BSON class maps are process-wide and the registration guard is not atomic across spec classes.
        lock (_registration)
        {
            CaptureStorage.RegisterSerializers();
        }
    }
}
#endif
