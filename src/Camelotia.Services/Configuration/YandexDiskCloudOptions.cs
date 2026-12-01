// Copyright (c) ReactiveUI and Contributors. All rights reserved.
// ReactiveUI and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Runtime.Serialization;

namespace Camelotia.Services.Configuration;

/// <summary>The Yandex Disk application settings.</summary>
[System.Diagnostics.DebuggerDisplay("YandexDiskCloudOptions: {CodeAuthClientId}")]
[DataContract]
public class YandexDiskCloudOptions
{
    /// <summary>Gets or sets the client secret for the authorization-code grant. The app supplies it from configuration.</summary>
    [DataMember]
    public string CodeAuthClientSecret { get; set; } = string.Empty;

    /// <summary>Gets or sets the client identifier for the authorization-code grant.</summary>
    [DataMember]
    public string CodeAuthClientId { get; set; } = "122661520b174cb5b85b4a3c26aa66f6";
}
