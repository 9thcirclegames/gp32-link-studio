namespace GP32.Link.Core.Sync;

/// <summary>A selected item to copy: where it is, where it goes (already named for the target) and its kind.</summary>
public sealed record TransferRoot(string SourcePath, string TargetPath, bool IsDirectory);

/// <summary>Turns two scanned trees (or a selection) into an ordered list of steps. Pure: it touches no store.</summary>
public static class SyncPlanner
{
    public static SyncPlan PlanSync(SyncMode mode, SyncTree pc, SyncTree smc, SyncOptions options) =>
        mode switch
        {
            SyncMode.Union => PlanUnion(pc, smc, options),
            SyncMode.MirrorToPc => PlanMirror(Side.Smc, smc, pc, options),
            _ => PlanMirror(Side.Pc, pc, smc, options),
        };

    /// <summary>
    /// Copies the selected roots (and everything under the folder roots) from <paramref name="from"/> to the other
    /// side. <paramref name="source"/> is keyed by source path, <paramref name="target"/> by target path. A root
    /// file keeps the name the caller chose; every other name headed for the SMC must be a valid 8.3 name.
    /// </summary>
    public static SyncPlan PlanTransfer(Side from, IReadOnlyList<TransferRoot> roots, SyncTree source, SyncTree target)
    {
        var plan = new Builder();
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sourceCollisions = CollisionPaths(source);
        var targetCollisions = CollisionPaths(target);
        var inside = DescendantsOf(roots.Where(r => r.IsDirectory).Select(r => r.SourcePath), source.Nodes);

        foreach (var root in roots)
        {
            if (!source.TryGet(root.SourcePath, out var rootNode))
                continue;

            if (sourceCollisions.Contains(root.SourcePath) || SyncPaths.HasAncestorIn(root.SourcePath, sourceCollisions)
                || targetCollisions.Contains(root.TargetPath) || SyncPaths.HasAncestorIn(root.TargetPath, targetCollisions))
            {
                plan.Add(new IgnoreStep(root.SourcePath, IgnoreReason.CaseCollision));
                blocked.Add(root.SourcePath);
                continue;
            }

            var nodes = new List<SyncNode> { rootNode };
            if (inside.TryGetValue(root.SourcePath, out var below))
                nodes.AddRange(below.OrderBy(n => n.Path, StringComparer.OrdinalIgnoreCase));

            foreach (var node in nodes)
            {
                if (IsBlocked(node.Path, blocked))
                    continue;

                var targetPath = Cased(root.TargetPath + node.Path[root.SourcePath.Length..], target);
                if (sourceCollisions.Contains(node.Path) || targetCollisions.Contains(targetPath))
                {
                    plan.Add(new IgnoreStep(node.Path, IgnoreReason.CaseCollision));
                    blocked.Add(node.Path);
                    continue;
                }

                var isRootFile = node.Path.Equals(root.SourcePath, StringComparison.OrdinalIgnoreCase) && !node.IsDirectory;
                var existing = target.Get(targetPath);
                if (existing is null)
                {
                    plan.AddNew(from, node, targetPath, validateName: !isRootFile, blocked);
                    continue;
                }

                if (node.IsDirectory != existing.IsDirectory)
                {
                    plan.Add(new IgnoreStep(node.Path, IgnoreReason.TypeMismatch));
                    blocked.Add(node.Path);
                }
                else if (!node.IsDirectory)
                {
                    plan.Add(Conflict(from, node, existing, targetPath));
                }
            }
        }

        return plan.Build();
    }

    private static SyncPlan PlanUnion(SyncTree pc, SyncTree smc, SyncOptions options)
    {
        var plan = new Builder();
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collisions = CollisionPaths(pc, smc);
        var paths = pc.Nodes.Select(n => n.Path).Concat(smc.Nodes.Select(n => n.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);

        foreach (var path in paths)
        {
            if (IsBlocked(path, blocked))
                continue;

            if (collisions.Contains(path))
            {
                plan.Add(new IgnoreStep(path, IgnoreReason.CaseCollision));
                blocked.Add(path);
                continue;
            }

            var onPc = pc.Get(path);
            var onSmc = smc.Get(path);
            if (onPc is not null && onSmc is not null)
            {
                if (onPc.IsDirectory != onSmc.IsDirectory)
                {
                    plan.Add(new IgnoreStep(path, IgnoreReason.TypeMismatch));
                    blocked.Add(path);
                }
                else if (!onPc.IsDirectory)
                {
                    plan.Add(options.SkipSameSize && onPc.Size == onSmc.Size
                        ? new SkipStep(path, SkipReason.SameSize)
                        : new ConflictStep(path, onPc.Path, onSmc.Path, onPc.Size, onSmc.Size, onPc.Modified, Direction: null));
                }
            }
            else if (onPc is not null)
            {
                plan.AddNew(Side.Pc, onPc, Cased(onPc.Path, smc), validateName: true, blocked);
            }
            else
            {
                plan.AddNew(Side.Smc, onSmc!, Cased(onSmc!.Path, pc), validateName: true, blocked);
            }
        }

        return plan.Build();
    }

    private static SyncPlan PlanMirror(Side from, SyncTree source, SyncTree target, SyncOptions options)
    {
        var plan = new Builder();
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collisions = CollisionPaths(source, target);
        blocked.UnionWith(collisions);

        foreach (var node in source.Nodes.OrderBy(n => n.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (IsBlocked(node.Path, blocked))
                continue;

            if (collisions.Contains(node.Path))
            {
                plan.Add(new IgnoreStep(node.Path, IgnoreReason.CaseCollision));
                blocked.Add(node.Path);
                continue;
            }

            var existing = target.Get(node.Path);
            if (existing is null)
            {
                plan.AddNew(from, node, Cased(node.Path, target), validateName: true, blocked);
            }
            else if (node.IsDirectory != existing.IsDirectory)
            {
                plan.Add(new IgnoreStep(node.Path, IgnoreReason.TypeMismatch));
                blocked.Add(node.Path);
            }
            else if (!node.IsDirectory)
            {
                plan.Add(options.SkipSameSize && node.Size == existing.Size
                    ? new SkipStep(node.Path, SkipReason.SameSize)
                    : Conflict(from, node, existing, existing.Path));
            }
        }

        foreach (var collision in collisions.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (source.TryGet(collision, out _) || IsBlocked(collision, blocked))
                continue;

            plan.Add(new IgnoreStep(collision, IgnoreReason.CaseCollision));
            blocked.Add(collision);
        }

        var extras = target.Nodes
            .Where(n => !source.TryGet(n.Path, out _) && !collisions.Contains(n.Path) && !IsBlocked(n.Path, blocked))
            .ToList();
        if (extras.Count > 0 && plan.KeptFiles == 0)
            throw new SyncPlanException(SyncPlanProblem.SourceEmpty);

        AddDeletions(plan, from.Opposite(), extras);
        return plan.Build();
    }

    // On the PC a folder that is entirely extra goes in one piece (one Recycle Bin entry); on the SMC every file and
    // then every folder is removed on its own, because rmdir on a folder with content is not proven to work.
    private static void AddDeletions(Builder plan, Side on, List<SyncNode> extras)
    {
        var extraPaths = extras.ToDictionary(n => n.Path, StringComparer.OrdinalIgnoreCase);

        if (on == Side.Pc)
        {
            var inside = DescendantsOf(extras.Where(n => n.IsDirectory).Select(n => n.Path), extras);
            foreach (var node in extras.OrderBy(n => n.Path, StringComparer.OrdinalIgnoreCase))
            {
                if (HasExtraAncestor(node.Path, extraPaths))
                    continue;

                if (!node.IsDirectory)
                {
                    plan.AddDeletion(new DeleteStep(node.Path, on, false, false, 1, 0, node.Size));
                    continue;
                }

                var below = inside.GetValueOrDefault(node.Path) ?? [];
                plan.AddDeletion(new DeleteStep(
                    node.Path, on, true, true,
                    below.Count(n => !n.IsDirectory), below.Count(n => n.IsDirectory) + 1, below.Sum(n => n.Size)));
            }

            return;
        }

        foreach (var file in extras.Where(n => !n.IsDirectory).OrderBy(n => n.Path, StringComparer.OrdinalIgnoreCase))
            plan.AddDeletion(new DeleteStep(file.Path, on, false, false, 1, 0, file.Size));
        foreach (var folder in extras.Where(n => n.IsDirectory).OrderByDescending(n => n.Path, StringComparer.OrdinalIgnoreCase))
            plan.AddDeletion(new DeleteStep(folder.Path, on, true, false, 0, 1, 0));
    }

    /// <summary>For each of the given folders, the nodes under it. One pass over the nodes, walking up their paths.</summary>
    private static Dictionary<string, List<SyncNode>> DescendantsOf(IEnumerable<string> folders, IEnumerable<SyncNode> nodes)
    {
        var result = folders.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(f => f, _ => new List<SyncNode>(), StringComparer.OrdinalIgnoreCase);
        if (result.Count == 0)
            return result;

        foreach (var node in nodes)
            for (var slash = node.Path.LastIndexOf('\\'); slash > 0; slash = node.Path.LastIndexOf('\\', slash - 1))
                if (result.TryGetValue(node.Path[..slash], out var list))
                    list.Add(node);

        return result;
    }

    private static bool HasExtraAncestor(string path, Dictionary<string, SyncNode> extras)
    {
        for (var slash = path.LastIndexOf('\\'); slash > 0; slash = path.LastIndexOf('\\', slash - 1))
            if (extras.TryGetValue(path[..slash], out var ancestor) && ancestor.IsDirectory)
                return true;
        return false;
    }

    private static HashSet<string> CollisionPaths(SyncTree tree) =>
        tree.Nodes.Where(node => tree.IsCollision(node.Path))
            .Select(node => node.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> CollisionPaths(SyncTree first, SyncTree second)
    {
        var result = CollisionPaths(first);
        result.UnionWith(CollisionPaths(second));
        return result;
    }

    private static ConflictStep Conflict(Side from, SyncNode source, SyncNode target, string targetPath) =>
        from == Side.Pc
            ? new ConflictStep(targetPath, source.Path, target.Path, source.Size, target.Size, source.Modified, SyncDirection.PcToSmc)
            : new ConflictStep(targetPath, target.Path, source.Path, target.Size, source.Size, target.Modified, SyncDirection.SmcToPc);

    private static bool IsBlocked(string path, HashSet<string> blocked) =>
        SyncPaths.HasAncestorIn(path, blocked);

    /// <summary>The path with the spelling the other side already uses for the folders it has, so the SMC sees the names it listed.</summary>
    private static string Cased(string path, SyncTree other)
    {
        var segments = path.Split('\\');
        var result = new List<string>(segments.Length);
        var lookup = "";
        foreach (var segment in segments)
        {
            lookup = lookup.Length == 0 ? segment : $"{lookup}\\{segment}";
            result.Add(other.TryGet(lookup, out var known) ? known.Name : segment);
        }

        return string.Join('\\', result);
    }

    private sealed class Builder
    {
        private readonly List<SyncStep> _deletions = [];
        private readonly List<SyncStep> _steps = [];

        public void Add(SyncStep step) => _steps.Add(step);

        public void AddDeletion(DeleteStep step) => _deletions.Add(step);

        /// <summary>A file or folder missing on the target: copy it or make it, unless the SMC could not hold it.</summary>
        public int KeptFiles => _steps.Count(step => step is CopyStep or ConflictStep or SkipStep);

        public void AddNew(Side from, SyncNode node, string targetPath, bool validateName, HashSet<string> blocked)
        {
            IgnoreReason? reason = null;
            if (from == Side.Pc)
            {
                reason = !Gp32Names.IsWithinPathLimit(targetPath) ? IgnoreReason.PathTooLong
                    : validateName && !Gp32Names.IsValid83(node.Name, node.IsDirectory) ? IgnoreReason.NotDos83
                    : (IgnoreReason?)null;
            }
            else if (!Gp32Names.IsValidOnPc(targetPath[(targetPath.LastIndexOf('\\') + 1)..]))
            {
                reason = IgnoreReason.NotValidOnPc;
            }

            if (reason is { } why)
            {
                _steps.Add(new IgnoreStep(node.Path, why));
                if (node.IsDirectory)
                    blocked.Add(node.Path);
                return;
            }

            _steps.Add(node.IsDirectory
                ? new MakeDirectoryStep(targetPath, from.Opposite())
                : new CopyStep(targetPath, node.Path, from, node.Size));
        }

        public SyncPlan Build() => new([.. _deletions, .. _steps]);
    }
}
