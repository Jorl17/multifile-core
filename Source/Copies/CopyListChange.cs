using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NzbDrone.Common.Serializer;

namespace NzbDrone.Core.Multifile.Copies
{
    /// <summary>
    /// The result of a change of the list, calculated without changing anything. No
    /// file becomes replaceable, and a file stays replaceable only when nothing can
    /// replace it that could not replace it before.
    /// </summary>
    public class CopyListChange
    {
        private readonly CopyList _oldList;
        private readonly CopyList _newList;

        /// <param name="oldList">The stored list.</param>
        /// <param name="newList">The list that a person entered. A new copy has a negative id until it is stored.</param>
        /// <param name="files">Every file of the library.</param>
        public CopyListChange(CopyList oldList, CopyList newList, List<CopyFile> files)
        {
            _oldList = oldList;
            _newList = newList;

            var moves = files.Select(CreateMove).ToList();
            var markedMoves = moves.Where(m => m.File.IsMarked).ToList();
            var sharedMoves = markedMoves.GroupBy(m => m.File.OwnerId).SelectMany(FindSharedCopies).ToHashSet();

            Moves = moves.Where(m => m.From?.Id != m.To?.Id).ToList();
            BecomesKept = markedMoves.Where(m => sharedMoves.Contains(m) || !StaysReplaceable(m)).Select(m => m.File).ToList();
            RemovedCopies = oldList.Copies.Where(c => newList.Find(c.Id) == null).ToList();
            Token = CreateToken();
        }

        public CopyList NewList => _newList;

        /// <summary>The files that are in another copy afterwards.</summary>
        public List<CopyMove> Moves { get; }

        public List<CopyFile> BecomesKept { get; }
        public List<MultifileCopy> RemovedCopies { get; }

        /// <summary>A hash of both lists and the result. It is equal only when a person confirms what they saw.</summary>
        public string Token { get; }

        public static bool IsNew(MultifileCopy copy)
        {
            return copy.Id < 0;
        }

        /// <summary>Return the old copy that contained the start of a copy. A new copy takes its profile settings.</summary>
        public MultifileCopy GetOrigin(MultifileCopy copy)
        {
            return _oldList.FindBySize(copy.Start);
        }

        private CopyMove CreateMove(CopyFile file)
        {
            // A file that a person had set to a removed copy is measured again.
            var isRemoved = _oldList.Find(file.SetCopyId) != null && _newList.Find(file.SetCopyId) == null;

            return new CopyMove
            {
                File = file,
                From = _oldList.Find(_oldList.GetCopyId(file.SetCopyId, file.MediaInfo)),
                To = _newList.Find(_newList.GetCopyId(isRemoved ? null : file.SetCopyId, file.MediaInfo))
            };
        }

        private bool StaysReplaceable(CopyMove move)
        {
            if (move.From == null || move.To == null)
            {
                return false;
            }

            // Another existing copy has its own profile settings, which can allow more.
            return (move.To.Id == move.From.Id || IsNew(move.To)) &&
                   _newList.GetRange(move.To).IsInside(_oldList.GetRange(move.From));
        }

        /// <summary>Return the marked files of one owner that share an item and a copy with another one, before or after the change.</summary>
        private static IEnumerable<CopyMove> FindSharedCopies(IEnumerable<CopyMove> ownerMoves)
        {
            var moves = ownerMoves.ToList();

            return moves.Where(move => moves.Any(other => other != move &&
                                                          other.File.ItemKeys.Overlaps(move.File.ItemKeys) &&
                                                          (IsSame(other.From, move.From) || IsSame(other.To, move.To))));
        }

        private static bool IsSame(MultifileCopy first, MultifileCopy second)
        {
            return first != null && first.Id == second?.Id;
        }

        private string CreateToken()
        {
            var content = new
            {
                Old = _oldList.Copies,
                New = _newList.Copies,
                Moves = Moves.Select(m => $"{Describe(m.File)} {m.From?.Id} {m.To?.Id}").OrderBy(m => m, StringComparer.Ordinal),
                BecomesKept = BecomesKept.Select(Describe).OrderBy(f => f, StringComparer.Ordinal)
            };

            using var sha = SHA256.Create();

            return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(content.ToJson())));
        }

        private static string Describe(CopyFile file)
        {
            return $"{file.OwnerId}/{file.RowId}/{file.RelativePath}";
        }
    }

    public class CopyMove
    {
        public CopyFile File { get; set; }

        /// <summary>The copy before the change, or null when it was unknown.</summary>
        public MultifileCopy From { get; set; }

        /// <summary>The copy after the change, or null when it is unknown then.</summary>
        public MultifileCopy To { get; set; }
    }
}
