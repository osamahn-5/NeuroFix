using System.Diagnostics.CodeAnalysis;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Fixes;

/// <summary>
/// السجل المغلق للبنات الإصلاح. يُبنى مرة واحدة من الكود؛ المعرّفات حساسة لحالة الأحرف،
/// وأي معرّف مكرر أو فارغ يوقف البناء فوراً.
/// </summary>
public sealed class FixRegistry : IFixRegistry
{
    private readonly Dictionary<string, IFixBrick> _byId = new(StringComparer.Ordinal);

    public FixRegistry(IEnumerable<IFixBrick> bricks)
    {
        ArgumentNullException.ThrowIfNull(bricks);

        var ordered = new List<IFixBrick>();
        foreach (var brick in bricks)
        {
            if (brick is null)
            {
                throw new ArgumentException("Fix brick list contains a null entry.", nameof(bricks));
            }

            if (string.IsNullOrWhiteSpace(brick.Id))
            {
                throw new ArgumentException("Fix brick id must not be empty.", nameof(bricks));
            }

            if (!_byId.TryAdd(brick.Id, brick))
            {
                throw new ArgumentException("Duplicate fix brick id: " + brick.Id, nameof(bricks));
            }

            ordered.Add(brick);
        }

        All = ordered.AsReadOnly();
    }

    public IReadOnlyCollection<IFixBrick> All { get; }

    public bool TryGet(string id, [NotNullWhen(true)] out IFixBrick? brick)
    {
        if (id is not null && _byId.TryGetValue(id, out var found))
        {
            brick = found;
            return true;
        }

        brick = null;
        return false;
    }
}
