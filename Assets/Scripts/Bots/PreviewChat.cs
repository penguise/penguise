using System;
using System.Collections.Generic;
using UnityEngine;

// Local chat for the preview match (Game opened in the Editor, no live connection): the local player types,
// LLM players post, and the panel shows both with the slots' names and colors. A message's SenderId is the
// author's slot. Same text rules and send limit as MatchChat; the live MatchChat path is not involved.
public sealed class PreviewChat
{
    // The preview chat of the running local match, or null (a live match uses MatchChat).
    public static PreviewChat Active { get; private set; }

    private readonly List<ChatMessage> messages = new List<ChatMessage>();
    private readonly ChatRateLimiter limiter = new ChatRateLimiter();
    private readonly Func<int, bool> canChat;

    public PreviewChat(GameLayout layout, Func<int, bool> canChat)
    {
        Layout = layout;
        this.canChat = canChat;
    }

    public GameLayout Layout { get; }
    public IReadOnlyList<ChatMessage> Messages => messages;
    public event Action<ChatMessage> MessageAdded;
    public event Action Cleared;

    public int LocalSlot => Layout != null ? Layout.LocalSlot : -1;
    public bool IsAvailable => CanChat(LocalSlot);
    public bool CanChat(int slot) => slot >= 0 && canChat(slot);

    public static void Activate(PreviewChat chat) => Active = chat;

    public static void Deactivate(PreviewChat chat)
    {
        if (Active == chat)
            Active = null;
    }

    // The local player's message.
    public ChatResult Send(string text) => Post(LocalSlot, text);

    public ChatResult Post(int slot, string text)
    {
        if (!CanChat(slot))
            return ChatResult.Unavailable;
        if (!ChatRules.TryNormalize(text, out string normalized))
            return ChatResult.Invalid;
        if (!limiter.TryConsume((ulong)slot, Time.realtimeSinceStartup))
            return ChatResult.RateLimited;
        var message = new ChatMessage((ulong)slot, normalized);
        messages.Add(message);
        while (messages.Count > MatchChat.MaxHistory)
            messages.RemoveAt(0);
        MessageAdded?.Invoke(message);
        return ChatResult.Accepted;
    }

    public void Clear()
    {
        messages.Clear();
        limiter.Clear();
        Cleared?.Invoke();
    }
}
