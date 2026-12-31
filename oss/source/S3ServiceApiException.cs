/* 
 * APS SDK
 *
 * The APS Platform contains an expanding collection of web service components that can be used with Autodesk cloud-based products or your own technologies. Take advantage of Autodesk’s expertise in design and engineering.
 *
 * oss
 *
 * The Object Storage Service (OSS) allows your application to download and upload raw files (such as PDF, XLS, DWG, or RVT) that are managed by the Data service.
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *      http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */
using System;
using System.Net;

namespace Autodesk.Oss
{
  /// <summary>
  /// An object that is returned when an API call to the S3 service fails.
  /// </summary>
  public class S3ServiceApiException : ServiceApiException
  {
    public int ErrorCode {get; set;}
    public S3ServiceApiException(String message, int errorCode) : base(message)
    {
      this.ErrorCode = errorCode;
    }

    /// <summary>
    /// 	Creates an exception that keeps the original exception and the HTTP status.
    /// </summary>
    /// <param name="message">
    /// 	The error message.
    /// </param>
    /// <param name="errorCode">
    /// 	The value of <see cref="ErrorCode"/>.
    /// </param>
    /// <param name="exception">
    /// 	The original exception, or <c>null</c> when there is none.
    /// </param>
    /// <param name="statusCode">
    /// 	The HTTP status, or <c>null</c> when no response arrived.
    /// </param>
    public S3ServiceApiException(string message, int errorCode, Exception exception, HttpStatusCode? statusCode) : base(message, exception, statusCode)
    {
      this.ErrorCode = errorCode;
    }
  }
}
