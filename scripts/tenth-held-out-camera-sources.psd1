@{
    'barter-bluff' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 30
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/time-lapse-video-bluff-erosion-barter-island-alaska'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/timelapse2019.mp4'
        DownloadSHA256 = 'CFF890877105548727881F176CEB765D79379221DCB639D216E35BAC052CA708'
        SHA256 = 'C74CC9E65E8B97C3DAF69C848ADB0D6AE552F4753756D87275F82E8390C1FEDF'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'mud-creek' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 18
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/uas-video-july-19-2017-mud-creek-landslide-big-sur'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/MudCreekDrone.mp4'
        DownloadSHA256 = '9E7712A55AA352242D8053D0725EB61D86BC2721125EFD2CF40997FE686EACAB'
        SHA256 = 'CD929A061CAE103F81B522366D69D5E380CAE3390F765F18A05927AB416BE897'
        VideoFilter = 'fps=30,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
    'canning-ice' = @{
        Size = '1280x720'
        Frames = 120
        StartSeconds = 24
        Rights = 'Public Domain (USGS)'
        SourcePage = 'https://www.usgs.gov/media/videos/under-ice-habitat-canning-river-delta'
        Source = 'https://usgs-ocapsv2-public-input-media.s3.us-west-2.amazonaws.com/assets/palladium/production/s3fs-public/atoms/video/CanningRiverDelta.mp4'
        DownloadSHA256 = 'D1B49CCD375F8B1CA3BCDF804617817F8EC6A278345554A4C9BB565B54B30F57'
        SHA256 = '31C2856EC2927C0C47B513DE14B28BF0B1693D4447DAED09E610B8199876BD72'
        VideoFilter = 'settb=1/30,setpts=N,scale=1280:720:force_original_aspect_ratio=increase:flags=lanczos,crop=1280:720,setsar=1,format=yuv420p'
    }
}
