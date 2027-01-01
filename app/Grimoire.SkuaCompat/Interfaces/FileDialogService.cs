using System;
using System.Collections.Generic;

namespace Skua.Core.Interfaces
{
    /// <summary>
    /// Dosya/folder secim diyaloglari. Headless ortamda gercek pencere acilmaz;
    /// host veya test onceden kuyruga yol koyar, servis bunlari sirayla dondurur.
    /// </summary>
    public class IFileDialogService
    {
        private readonly Queue<string> _openFileQueue = new Queue<string>();
        private readonly Queue<string> _openFolderQueue = new Queue<string>();
        private readonly Queue<string> _saveQueue = new Queue<string>();
        private readonly Queue<IEnumerable<string>> _openTextQueue = new Queue<IEnumerable<string>>();
        private readonly List<string> _savedTexts = new List<string>();

        public virtual void EnqueueOpenFile(string path) { _openFileQueue.Enqueue(path); }
        public virtual void EnqueueOpenFolder(string path) { _openFolderQueue.Enqueue(path); }
        public virtual void EnqueueSave(string path) { _saveQueue.Enqueue(path); }
        public virtual void EnqueueOpenText(IEnumerable<string> contents) { _openTextQueue.Enqueue(contents); }
        public virtual IReadOnlyList<string> SavedTexts { get { return _savedTexts; } }

        public virtual string OpenFile()
        {
            return _openFileQueue.Count > 0 ? _openFileQueue.Dequeue() : null;
        }

        public virtual string OpenFile(string filters)
        {
            return OpenFile();
        }

        public virtual string OpenFile(string initialDirectory, string filters)
        {
            return OpenFile();
        }

        public virtual string OpenFolder()
        {
            return _openFolderQueue.Count > 0 ? _openFolderQueue.Dequeue() : null;
        }

        public virtual string OpenFolder(string initialDirectory)
        {
            return OpenFolder();
        }

        public virtual IEnumerable<string> OpenText()
        {
            if (_openTextQueue.Count == 0)
                return new List<string>();

            IEnumerable<string> contents = _openTextQueue.Dequeue();
            return contents == null ? new List<string>() : new List<string>(contents);
        }

        public virtual string Save()
        {
            return _saveQueue.Count > 0 ? _saveQueue.Dequeue() : null;
        }

        public virtual string Save(string filters)
        {
            return Save();
        }

        public virtual string Save(string initialDirectory, string filters)
        {
            return Save();
        }

        public virtual void SaveText(string contents)
        {
            _savedTexts.Add(contents ?? string.Empty);
        }

        public virtual void SaveText(IEnumerable<string> contents)
        {
            if (contents == null)
            {
                _savedTexts.Add(string.Empty);
                return;
            }

            _savedTexts.Add(string.Join(Environment.NewLine, contents));
        }
    }
}
