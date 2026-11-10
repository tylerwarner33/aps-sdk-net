using System;
using System.Collections.Generic;
using System.Linq;

namespace Autodesk.DataManagement.Model;

/// <summary>
/// 	Helpers for writing <see cref="QueryFilter"/> clauses into a query dictionary.
/// </summary>
public static class QueryFilterExtensions
{
    /// <summary>
    /// 	Writes filter clauses into a query parameter dictionary.
    /// 	Call this after all legacy <c>SetQueryParameter</c> calls for the operation.
    /// </summary>
    /// <remarks>
    /// 	Clauses within <paramref name="filters"/> that render to the same key have their values
    /// 	merged, preserving the API's OR-within-a-field semantics.
    /// 	A clause that collides with a key already populated by a legacy <c>filter*</c> parameter
    /// 	throws, rather than silently changing the query's meaning.
    /// 	Supply the field through one mechanism or the other.
    /// 	An explicit <c>-eq</c> clause on a field that a legacy parameter also sets throws for the
    /// 	same reason.
    /// 	The check compares rendered keys, so it does not catch a clause that names the same
    /// 	underlying field in its other form - a legacy <c>filterExtensionType</c> renders
    /// 	<c>filter[extension.type]</c> and does not collide with a clause on
    /// 	<c>attributes.extension.type</c>. Both are then sent and ANDed by the service.
    /// </remarks>
    /// <param name="dictionary">
    /// 	Query parameter dictionary to write into.
    /// </param>
    /// <param name="filters">
    /// 	Filter clauses to render. A null value is a no-op.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// 	<paramref name="dictionary"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// 	A clause collides with a legacy filter parameter on the same rendered key, or an explicit
    /// 	<c>-eq</c> clause compares a field that a legacy filter parameter also sets.
    /// </exception>
    public static void SetFilterParameters(
        this IDictionary<string, object> dictionary,
        IEnumerable<QueryFilter> filters)
    {
        if (dictionary is null)
        {
            throw new ArgumentNullException(nameof(dictionary));
        }

        if (filters is null)
        {
            return;
        }

        // Stage first so that merging happens only among the supplied clauses, and any collision
        // with a legacy parameter is detected rather than merged into.
        Dictionary<string, List<string>> staged = new(StringComparer.Ordinal);

        foreach (QueryFilter filter in filters)
        {
            if (filter is null)
            {
                continue;
            }

            // The explicit -eq form and the implicit form are the same comparison. The legacy
            // parameters always render the implicit form, so check for it here too.
            if (filter.Comparison == ComparisonType.EqualTo)
            {
                string implicitKey = $"filter[{filter.FieldName}]";

                if (dictionary.ContainsKey(implicitKey))
                {
                    throw new ArgumentException(
                        $"The filter '{filter.QueryKey}' compares the same field as the legacy filter " +
                        $"parameter '{implicitKey}'. Use one or the other.",
                        nameof(filters));
                }
            }

            if (!staged.TryGetValue(filter.QueryKey, out List<string> values))
            {
                values = new List<string>();
                staged[filter.QueryKey] = values;
            }

            values.AddRange(filter.Values);
        }

        foreach (KeyValuePair<string, List<string>> entry in staged)
        {
            if (dictionary.ContainsKey(entry.Key))
            {
                throw new ArgumentException(
                    $"The filter '{entry.Key}' was supplied both through a legacy filter " +
                    "parameter and through the filters collection. Use one or the other.",
                    nameof(filters));
            }

            // Each clause already holds non-empty, de-duplicated values. De-duplicate once more
            // across merged clauses so the rendered value matches QueryFilter.QueryValue.
            dictionary[entry.Key] = string.Join(",", entry.Value.Distinct(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// 	Guards the default body of each <c>filters</c> overload on the <c>I*Api</c> interfaces.
    /// </summary>
    /// <remarks>
    /// 	An implementation written before the <c>filters</c> overloads existed does not have them.
    /// 	The interface default then forwards to the original operation, which cannot apply a clause.
    /// 	Dropping the clauses without an error would return unfiltered data, so this throws.
    /// 	A null or empty collection has nothing to apply and is accepted.
    /// </remarks>
    /// <param name="filters">
    /// 	Filter clauses passed to the interface default.
    /// </param>
    /// <exception cref="NotSupportedException">
    /// 	<paramref name="filters"/> holds a clause.
    /// </exception>
    internal static void ThrowIfFiltersAreNotSupported(IEnumerable<QueryFilter> filters)
    {
        if (filters is not null && filters.Any(filter => filter is not null))
        {
            throw new NotSupportedException(
                "This implementation of the API interface does not implement the filters overload. " +
                "Implement the overload, or pass no filter clauses.");
        }
    }
}
