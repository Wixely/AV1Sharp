@{
    'hermann-flood' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 8
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/testing-new-drone-technology-measure-floodwaters'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/Drone.MO.3.2019.mp4'
        DownloadSHA256 = '3DCC5A739D0CB5CE9C2925843399DBA6A76D5C98517484FC089A897194874D5B'
        SHA256 = '16ACDBAB39D7009174405D495EDFFB4D92925D2B99676F1C8577A362AF25B01A'
        VideoFilter = 'settb=1/30,setpts=N,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'lakebed-transect' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 12
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/partial-transect-dive-camera'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/Partial%20Transect%20with%20Dive%20Camera.mp4'
        DownloadSHA256 = '89B92120B34CF49ED680A156071FF5B980B2ECCC1EA08B129D19644E20846866'
        SHA256 = '8AD78ACB5E53ECAD63FE908356BEA8CCFC158C21E29ADDB5C5DEE7C2696F4BD3'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'madeira-runup' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 8
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/wave-runup-during-tropical-storm-colin-madeira-beach-florida'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/runup-USGS-intro.mp4'
        DownloadSHA256 = 'D7074D32ED5DA11E0BAB00FA815D5E767AFD8F2718726E3BD95F83594E8EA346'
        SHA256 = 'E32F687AC2D480E0B59E55B9E14BA18C6E6C7691B970151FBFCB18C3BD385707'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
}
